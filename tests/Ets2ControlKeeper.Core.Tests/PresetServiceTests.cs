using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Presets;
using Ets2ControlKeeper.Core.Services;

namespace Ets2ControlKeeper.Core.Tests;

public class PresetServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SaveFromProfile_RealProfile_ExtractsControlsSettingsDevicesAndVersion()
    {
        using var fake = new FakeEts2Home();
        string dir = fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, withConfigLocal: true);
        using var appData = new TempFolder();
        var store = new PresetStore(appData.Combine("Presets"));
        var probe = new FixedGameProcessProbe(false);
        var service = new PresetService(store, probe);
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        SavePresetResult result = service.SaveFromProfile(profile, "Meu PXN V10", includeDrivingSettings: true, DeviceFixtures.Both(), now: T0);

        Assert.Empty(result.Warnings);
        ControlPreset preset = result.Preset;
        Assert.Equal("Meu PXN V10", preset.Name);
        Assert.Equal("Draghoul", preset.SourceProfileName);
        Assert.Equal(FakeEts2Home.DragoulHex, preset.SourceProfileFolder);
        Assert.Equal("1.62.4.2", preset.GameVersion);
        Assert.Equal(32, preset.ControlsVersion);
        Assert.Equal(600, preset.ControlsLineCount);
        Assert.Equal(11, preset.LocalSettings.Count);
        Assert.Equal("2", preset.LocalSettings["g_trans"]);
        Assert.Equal("range", preset.LocalSettings["g_hshifter_layout"]);
        Assert.Equal(8, preset.DrivingSettings.Count);
        Assert.Equal("1", preset.DrivingSettings["g_abs"]);
        Assert.Equal(2, preset.Devices.Count);
        Assert.Equal("PXN-A3?0", preset.Devices.Single(d => d.Slot == "joy").DisplayName);
        Assert.Equal("PXN-V10 Wheel", preset.Devices.Single(d => d.Slot == "joy2").DisplayName);
        Assert.Equal(File.ReadAllText(Path.Combine(dir, "controls.sii")), store.LoadControlsText(preset.Id));
        Assert.Equal(T0, preset.CreatedAtUtc);
        Assert.Single(store.List());
    }

    [Fact]
    public void SaveFromProfile_WithoutDrivingSettings_LeavesDrivingEmpty()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var service = new PresetService(new PresetStore(appData.Combine("Presets")), new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        SavePresetResult result = service.SaveFromProfile(profile, "Sem aids", includeDrivingSettings: false, DeviceFixtures.Both(), now: T0);

        Assert.Empty(result.Preset.DrivingSettings);
        Assert.Empty(result.Warnings);
        Assert.Equal(11, result.Preset.LocalSettings.Count);
    }

    [Fact]
    public void SaveFromProfile_WithoutConfigLocal_WarnsAndStillSavesControls()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, withConfigLocal: false);
        using var appData = new TempFolder();
        var service = new PresetService(new PresetStore(appData.Combine("Presets")), new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        SavePresetResult result = service.SaveFromProfile(profile, "Só controles", includeDrivingSettings: false, DeviceFixtures.Both(), now: T0);

        Assert.Empty(result.Preset.LocalSettings);
        Assert.Contains(result.Warnings, w => w.Contains("config_local.cfg não encontrado"));
    }

    [Fact]
    public void SaveFromProfile_MissingControls_ThrowsValidation()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: false);
        using var appData = new TempFolder();
        var service = new PresetService(new PresetStore(appData.Combine("Presets")), new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        PresetValidationException ex = Assert.Throws<PresetValidationException>(
            () => service.SaveFromProfile(profile, "Novo", false, DeviceFixtures.Both(), now: T0));
        Assert.Contains("Opções → Controles", ex.Message);
    }

    [Fact]
    public void SaveFromProfile_InvalidControls_ThrowsValidation()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, controlsText: "corrompido");
        using var appData = new TempFolder();
        var service = new PresetService(new PresetStore(appData.Combine("Presets")), new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        Assert.Throws<PresetValidationException>(
            () => service.SaveFromProfile(profile, "Novo", false, DeviceFixtures.Both(), now: T0));
    }

    [Fact]
    public void SaveFromProfile_GameRunning_IsBlocked()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var probe = new FixedGameProcessProbe(true);
        var service = new PresetService(new PresetStore(appData.Combine("Presets")), probe);
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        Assert.Throws<GameRunningException>(
            () => service.SaveFromProfile(profile, "Novo", false, DeviceFixtures.Both(), now: T0));
    }

    [Fact]
    public void UpdateFromProfile_ReplacesControlsAndMetadata_KeepsIdNameAndCreation()
    {
        using var fake = new FakeEts2Home();
        string dir = fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, withConfigLocal: true);
        using var appData = new TempFolder();
        var store = new PresetStore(appData.Combine("Presets"));
        var probe = new FixedGameProcessProbe(false);
        var service = new PresetService(store, probe);
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        SavePresetResult created = service.SaveFromProfile(profile, "Meu PXN V10", includeDrivingSettings: true, DeviceFixtures.Both(), now: T0);
        string oldControls = store.LoadControlsText(created.Preset.Id);

        // Simula o mapeador gravando um botão novo no perfil.
        string controlsPath = Path.Combine(dir, "controls.sii");
        string edited = File.ReadAllText(controlsPath).Replace(
            "mix engine `keyboard.e?0 | semantical.engine?0`",
            "mix engine `joy2.b10?0 | keyboard.e?0 | semantical.engine?0`");
        File.WriteAllText(controlsPath, edited);

        DateTimeOffset t1 = T0.AddMinutes(10);
        SavePresetResult updated = service.UpdateFromProfile(created.Preset, profile, includeDrivingSettings: false, DeviceFixtures.Both(), now: t1);

        Assert.Empty(updated.Warnings);
        ControlPreset preset = updated.Preset;
        Assert.Equal(created.Preset.Id, preset.Id);
        Assert.Equal("Meu PXN V10", preset.Name);
        Assert.Equal(T0, preset.CreatedAtUtc);
        Assert.Equal(t1, preset.UpdatedAtUtc);
        Assert.Equal(32, preset.ControlsVersion);
        Assert.Equal(600, preset.ControlsLineCount);
        Assert.Equal(11, preset.LocalSettings.Count);
        Assert.Empty(preset.DrivingSettings);
        Assert.Equal(edited, store.LoadControlsText(preset.Id));
        Assert.NotEqual(oldControls, store.LoadControlsText(preset.Id));
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(edited))), preset.ControlsFileSha256);
        ControlPreset listed = Assert.Single(store.List());
        Assert.Equal(edited, store.LoadControlsText(listed.Id));
    }

    [Fact]
    public void UpdateFromProfile_GameRunning_IsBlockedAndPresetStaysIntact()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, withConfigLocal: true);
        using var appData = new TempFolder();
        var store = new PresetStore(appData.Combine("Presets"));
        var probe = new FixedGameProcessProbe(false);
        var service = new PresetService(store, probe);
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();
        SavePresetResult created = service.SaveFromProfile(profile, "Preset", includeDrivingSettings: true, DeviceFixtures.Both(), now: T0);

        probe.SetRunning(true);
        Assert.Throws<GameRunningException>(() =>
            service.UpdateFromProfile(created.Preset, profile, includeDrivingSettings: true, DeviceFixtures.Both(), now: T0.AddMinutes(1)));

        Assert.Equal(created.Preset.ControlsFileSha256, Assert.Single(store.List()).ControlsFileSha256);
        Assert.Equal(T0, Assert.Single(store.List()).UpdatedAtUtc);
    }

    [Fact]
    public void UpdateFromProfile_WithoutConfigCfg_KeepsExistingDrivingSettingsAndWarns()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, withConfigLocal: true);
        string configPath = Path.Combine(fake.Home, "config.cfg");
        File.Delete(configPath);
        using var appData = new TempFolder();
        var store = new PresetStore(appData.Combine("Presets"));
        var service = new PresetService(store, new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        // Cria o preset com ajustes de condução a partir de um home que ainda tinha config.cfg.
        File.Copy(TestPaths.Fixture("config-global-real.cfg"), configPath);
        SavePresetResult created = service.SaveFromProfile(profile, "Com aids", includeDrivingSettings: true, DeviceFixtures.Both(), now: T0);
        Assert.Equal(8, created.Preset.DrivingSettings.Count);
        File.Delete(configPath);

        SavePresetResult updated = service.UpdateFromProfile(created.Preset, profile, includeDrivingSettings: true, DeviceFixtures.Both(), now: T0.AddMinutes(1));

        Assert.Equal(8, updated.Preset.DrivingSettings.Count);
        Assert.Equal("1", updated.Preset.DrivingSettings["g_abs"]);
        string warning = Assert.Single(updated.Warnings);
        Assert.Contains("mantidos", warning);
        Assert.Contains("config.cfg", warning);
    }

    [Fact]
    public void UpdateFromProfile_WithoutDrivingFlag_RemovesDrivingSettingsFromPreset()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true, withConfigLocal: true);
        using var appData = new TempFolder();
        var store = new PresetStore(appData.Combine("Presets"));
        var service = new PresetService(store, new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();
        SavePresetResult created = service.SaveFromProfile(profile, "Com aids", includeDrivingSettings: true, DeviceFixtures.Both(), now: T0);

        SavePresetResult updated = service.UpdateFromProfile(created.Preset, profile, includeDrivingSettings: false, DeviceFixtures.Both(), now: T0.AddMinutes(1));

        Assert.Empty(updated.Preset.DrivingSettings);
        Assert.Empty(updated.Warnings);
    }

    [Fact]
    public void SaveFromProfile_DisconnectedDevices_UsesVidPidFallbackName()
    {
        using var fake = new FakeEts2Home();
        fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var service = new PresetService(new PresetStore(appData.Combine("Presets")), new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        SavePresetResult result = service.SaveFromProfile(profile, "Offline", false, [], "1.62.4.2", T0);

        Assert.Equal("joy (VID 11FF · PID A301)", result.Preset.Devices[0].DisplayName);
        Assert.Equal("joy2 (VID 11FF · PID 3245)", result.Preset.Devices[1].DisplayName);
    }
}
