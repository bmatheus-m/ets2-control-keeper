using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.Core.Tests;

public class ProfileScannerTests
{
    [Fact]
    public void Scan_FindsSteamAndLocalProfiles_WithDecodedNamesAndStatus()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        fake.AddSteamProfile("4D617468756573", withControls: false, withConfigLocal: false);
        fake.AddLocalProfile("4C6F63616C", withControls: true);
        fake.AddLocalProfile("496E76616C69646F", withControls: true, controlsText: "lixo");

        // Pasta de backup de atualização não deve ser confundida com steam_profiles.
        string backup = Path.Combine(fake.Home, "steam_profiles(1.62.4.2s).bak", "414141");
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, "controls.sii"), SampleControls.Create());

        ProfileScanResult result = Ets2ProfileScanner.Scan(fake.Home);

        Assert.Empty(result.Errors);
        Assert.Equal(4, result.Profiles.Count);
        Assert.Equal(Ets2ProfileKind.SteamCloud, result.Profiles[0].Kind);
        Assert.Equal(FakeEts2Home.DragoulName, result.Profiles[0].Name);
        Assert.Equal(FakeEts2Home.DragoulHex, result.Profiles[0].Id);
        Assert.True(result.Profiles[0].HasControlsFile);
        Assert.True(result.Profiles[0].ControlsValid);
        Assert.Equal(32, result.Profiles[0].ControlsVersion);
        Assert.Equal(600, result.Profiles[0].ControlsLineCount);
        Assert.True(result.Profiles[0].HasConfigLocal);
        Assert.Equal("controles v32 · 600 linhas", result.Profiles[0].ControlsStatusLabel);

        Ets2Profile mathues = result.Profiles.Single(p => p.Name == "Mathues");
        Assert.Equal(Ets2ProfileKind.SteamCloud, mathues.Kind);
        Assert.False(mathues.HasControlsFile);
        Assert.False(mathues.ControlsValid);
        Assert.Equal("sem controls.sii", mathues.ControlsStatusLabel);

        Ets2Profile local = result.Profiles.Single(p => p.Name == "Local");
        Assert.Equal(Ets2ProfileKind.Local, local.Kind);
        Assert.True(local.ControlsValid);

        Ets2Profile invalid = result.Profiles.Single(p => p.Name == "Invalido");
        Assert.True(invalid.HasControlsFile);
        Assert.False(invalid.ControlsValid);
        Assert.Equal("controls.sii inválido", invalid.ControlsStatusLabel);
    }

    [Fact]
    public void Scan_MissingHome_ReturnsError()
    {
        ProfileScanResult result = Ets2ProfileScanner.Scan(Path.Combine(Path.GetTempPath(), "nao-existe-" + Guid.NewGuid().ToString("N")));
        Assert.Empty(result.Profiles);
        Assert.Single(result.Errors);
    }

    [Theory]
    [InlineData("44726167686F756C", "Draghoul")]
    [InlineData("4D617468756573", "Mathues")]
    public void TryDecodeHexName_ValidHex_Decodes(string hex, string expected)
    {
        Assert.Equal(expected, Ets2ProfileScanner.TryDecodeHexName(hex));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("nome-normal")]
    [InlineData("FFFE")]
    [InlineData("00")]
    public void TryDecodeHexName_Invalid_ReturnsNull(string value)
    {
        Assert.Null(Ets2ProfileScanner.TryDecodeHexName(value));
    }
}

public class Ets2HomeLocatorTests
{
    [Fact]
    public void Find_SkipsInvalidCandidatesAndReturnsFirstValidHome()
    {
        using var temp = new TempFolder();
        string invalid = temp.Combine("Outra Pasta");
        string valid = temp.Combine("Euro Truck Simulator 2");
        Directory.CreateDirectory(invalid);
        Directory.CreateDirectory(Path.Combine(valid, "steam_profiles"));

        string? found = Ets2HomeLocator.Find([temp.Combine("nao-existe"), invalid, valid]);

        Assert.Equal(Path.GetFullPath(valid), found);
    }

    [Fact]
    public void Find_NoValidCandidate_ReturnsNull()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.Combine("vazia"));
        Assert.Null(Ets2HomeLocator.Find([temp.Combine("vazia"), temp.Combine("nao-existe")]));
    }

    [Fact]
    public void LooksLikeEts2Home_AcceptsConfigProfilesOrSteamProfiles()
    {
        using var temp = new TempFolder();

        string withConfig = temp.Combine("a");
        Directory.CreateDirectory(withConfig);
        File.WriteAllText(Path.Combine(withConfig, "config.cfg"), "uset g_game_version \"1.0\"\r\n");
        Assert.True(Ets2HomeLocator.LooksLikeEts2Home(withConfig));

        string withProfiles = temp.Combine("b");
        Directory.CreateDirectory(Path.Combine(withProfiles, "profiles"));
        Assert.True(Ets2HomeLocator.LooksLikeEts2Home(withProfiles));

        string withSteam = temp.Combine("c");
        Directory.CreateDirectory(Path.Combine(withSteam, "steam_profiles"));
        Assert.True(Ets2HomeLocator.LooksLikeEts2Home(withSteam));

        string empty = temp.Combine("d");
        Directory.CreateDirectory(empty);
        Assert.False(Ets2HomeLocator.LooksLikeEts2Home(empty));
        Assert.False(Ets2HomeLocator.LooksLikeEts2Home(Path.Combine(temp.Root, "nao-existe")));
    }

    [Fact]
    public void BuildDefaultCandidates_UsesEts2FolderName()
    {
        IReadOnlyList<string> candidates = Ets2HomeLocator.BuildDefaultCandidates();
        Assert.NotEmpty(candidates);
        Assert.All(candidates, c => Assert.EndsWith("Euro Truck Simulator 2", c, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(candidates.Count, candidates.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}

public class GameVersionReaderTests
{
    [Fact]
    public void Read_PrefersConfigCfg()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.Combine("config.cfg"), "uset g_game_version \"1.62.4.2\"\r\n");
        File.WriteAllText(temp.Combine("game.log.txt"), "Euro Truck Simulator 2 init ver.9.9.9s\r\n");
        Assert.Equal("1.62.4.2", GameVersionReader.Read(temp.Root));
    }

    [Fact]
    public void Read_FallsBackToGameLog()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.Combine("game.log.txt"), "00:00:03.673 : Euro Truck Simulator 2 init ver.1.63.1.0s (rev. abc)\r\n");
        Assert.Equal("1.63.1.0s", GameVersionReader.Read(temp.Root));
    }

    [Fact]
    public void Read_FallsBackToBackupFolderName()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.Combine("steam_profiles(1.62.4.2s).bak"));
        Assert.Equal("1.62.4.2s", GameVersionReader.Read(temp.Root));
    }

    [Fact]
    public void Read_NoSource_ReturnsUnknown()
    {
        using var temp = new TempFolder();
        Assert.Equal("Desconhecida", GameVersionReader.Read(temp.Root));
    }
}
