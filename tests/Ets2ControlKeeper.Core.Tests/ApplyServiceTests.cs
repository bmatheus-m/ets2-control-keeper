using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Presets;
using Ets2ControlKeeper.Core.Services;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class ApplyServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 19, 0, 0, TimeSpan.Zero);
    private const string MathuesHex = "4D617468756573";

    private sealed class Context : IDisposable
    {
        private readonly TempFolder _appData = new();

        public Context()
        {
            Fake = new FakeEts2Home();
            Store = new PresetStore(_appData.Combine("Presets"));
            Backups = new BackupStore(_appData.Combine("Backups"));
            Probe = new FixedGameProcessProbe(false);
            Planner = new ApplyPlanner();
            Service = new ApplyService(Backups, Probe);
        }

        public FakeEts2Home Fake { get; }

        public PresetStore Store { get; }

        public BackupStore Backups { get; }

        public FixedGameProcessProbe Probe { get; }

        public ApplyPlanner Planner { get; }

        public ApplyService Service { get; }

        public Ets2Profile Profile(string hex, Ets2ProfileKind kind = Ets2ProfileKind.SteamCloud) =>
            Ets2ProfileScanner.Scan(Fake.Home).Profiles.Single(p => p.Id == hex && p.Kind == kind);

        public ControlPreset CreateRealPreset(string name = "PXN V10", bool withDriving = true)
        {
            string controls = TestPaths.ReadFixture("controls-v32-real.sii");
            Dictionary<string, string> local = ConfigFile.ExtractKeys(TestPaths.ReadFixture("config_local-real.cfg"), ConfigKeys.LocalControlKeys);
            Dictionary<string, string> driving = withDriving
                ? ConfigFile.ExtractKeys(TestPaths.ReadFixture("config-global-real.cfg"), ConfigKeys.DrivingAidKeys)
                : new Dictionary<string, string>();
            var devices = new List<PresetDeviceInfo>
            {
                new() { Slot = "joy", InstanceGuid = DeviceFixtures.PedalsInstance, ProductGuid = DeviceFixtures.PedalsProduct, DisplayName = "PXN-A3?0" },
                new() { Slot = "joy2", InstanceGuid = DeviceFixtures.WheelInstance, ProductGuid = DeviceFixtures.WheelProduct, DisplayName = "PXN-V10 Wheel" },
            };
            return Store.Create(name, controls, "Draghoul", FakeEts2Home.DragoulHex, "1.62.4.2", local, driving, devices, T0);
        }

        public ApplyPlan Plan(
            ControlPreset preset,
            Ets2Profile target,
            IReadOnlyList<InputDeviceInfo>? devices = null,
            bool includeDriving = false,
            string? deviceScanError = null)
        {
            return Planner.BuildPlan(
                preset,
                Store.LoadControlsText(preset.Id),
                target,
                devices ?? DeviceFixtures.Both(),
                includeDriving,
                Probe.IsRunning(),
                deviceScanError);
        }

        public void Dispose()
        {
            Fake.Dispose();
            _appData.Dispose();
        }
    }

    [Fact]
    public void NewProfileWithoutControls_PlanAppliesFullFileAndCreatesConfig_ThenRestoreRemovesBoth()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: false, withConfigLocal: false);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(preset, target);

        Assert.Equal(ApplyStrategy.NewFile, plan.Strategy);
        Assert.True(plan.ControlsWillBeWritten);
        Assert.True(plan.ConfigLocalWillBeWritten);
        Assert.False(plan.ConfigCfgWillBeWritten);
        Assert.True(plan.HasChanges);
        Assert.Empty(plan.Warnings);
        Assert.Equal(TestPaths.ReadFixture("controls-v32-real.sii"), plan.NewControlsText);
        Assert.NotNull(plan.NewConfigLocalText);
        Assert.Contains("uset g_trans \"2\"\r\n", plan.NewConfigLocalText);
        Assert.Contains("uset g_hshifter_layout \"range\"\r\n", plan.NewConfigLocalText);
        Assert.All(plan.Devices, d => Assert.Equal(RemapStatus.Same, d.Status));

        ApplyResult result = ctx.Service.Apply(plan, T0);

        Assert.True(result.Changed);
        Assert.NotNull(result.Backup);
        Assert.Equal(["controls.sii", "config_local.cfg"], result.WrittenFiles);
        string controlsPath = Path.Combine(target.DirectoryPath, "controls.sii");
        string localPath = Path.Combine(target.DirectoryPath, "config_local.cfg");
        Assert.Equal(plan.NewControlsText, File.ReadAllText(controlsPath));
        Assert.Equal(plan.NewConfigLocalText, File.ReadAllText(localPath));
        Assert.Equal(32, ControlsParser.Parse(File.ReadAllText(controlsPath)).Version);

        BackupManifest manifest = result.Backup!;
        Assert.All(manifest.Files, f => Assert.False(f.ExistedBefore));
        BackupManifest listed = ctx.Backups.List().Single();
        Assert.Equal("Aplicar preset", listed.Reason);
        Assert.Equal("PXN V10", listed.PresetName);

        RestoreResult restored = ctx.Service.RestoreBackup(manifest, T0.AddMinutes(5));

        Assert.True(restored.Changed);
        Assert.False(File.Exists(controlsPath));
        Assert.False(File.Exists(localPath));
        Assert.Contains("controls.sii (removido)", restored.RestoredFiles);
        Assert.Contains("config_local.cfg (removido)", restored.RestoredFiles);
        Assert.NotNull(restored.SafetyBackup);
        Assert.Equal(2, ctx.Backups.List().Count);
    }

    [Fact]
    public void SameVersionProfile_ReplacesFiles_AndRestoreRoundTripsExactly()
    {
        using var ctx = new Context();
        string targetControls = TestPaths.ReadFixture("controls-v32-real.sii")
            .Replace("mix gear1 `joy2.b23?0 | semantical.gear1?0`", "mix gear1 `joy2.b5?0 | semantical.gear1?0`");
        string targetLocal = TestPaths.ReadFixture("config_local-real.cfg")
            .Replace("uset g_trans \"2\"", "uset g_trans \"1\"")
            .Replace("uset g_steer_anim_range \"900\"", "uset g_steer_anim_range \"600\"");
        string targetDir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true, targetControls, targetLocal);
        string controlsPath = Path.Combine(targetDir, "controls.sii");
        string localPath = Path.Combine(targetDir, "config_local.cfg");
        byte[] originalControlsBytes = File.ReadAllBytes(controlsPath);
        byte[] originalLocalBytes = File.ReadAllBytes(localPath);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(preset, target);

        Assert.Equal(ApplyStrategy.ReplaceSameVersion, plan.Strategy);
        Assert.True(plan.ControlsWillBeWritten);
        Assert.True(plan.ConfigLocalWillBeWritten);
        Assert.Equal(2, plan.ChangedLocalKeys.Count());
        KeyChange transChange = plan.ChangedLocalKeys.Single(c => c.Key == "g_trans");
        Assert.Equal("1", transChange.OldValue);
        Assert.Equal("2", transChange.NewValue);
        Assert.Contains("bindings diferentes", plan.ControlsSummary);

        ApplyResult result = ctx.Service.Apply(plan, T0);

        Assert.Equal(TestPaths.ReadFixture("controls-v32-real.sii"), File.ReadAllText(controlsPath));
        string updatedLocal = File.ReadAllText(localPath);
        Assert.Contains("uset g_trans \"2\"", updatedLocal);
        Assert.Contains("uset g_steer_anim_range \"900\"", updatedLocal);
        Assert.Contains("uset s_master_volume \"0.75\"", updatedLocal);
        Assert.DoesNotContain("uset g_trans \"1\"", updatedLocal);
        BackupManifest manifest = result.Backup!;
        Assert.All(manifest.Files, f => Assert.True(f.ExistedBefore));
        Assert.All(manifest.Files, f => Assert.NotNull(f.BackupFileName));
        Assert.True(File.Exists(ctx.Backups.GetBackupFilePath(manifest, manifest.Files[0])));

        RestoreResult restored = ctx.Service.RestoreBackup(manifest, T0.AddMinutes(1));

        Assert.Equal(originalControlsBytes, File.ReadAllBytes(controlsPath));
        Assert.Equal(originalLocalBytes, File.ReadAllBytes(localPath));
        Assert.Contains("controls.sii", restored.RestoredFiles);
        Assert.Contains("config_local.cfg", restored.RestoredFiles);
        Assert.NotNull(restored.SafetyBackup);
        Assert.Equal(2, ctx.Backups.List().Count);
    }

    [Fact]
    public void SameVersionProfile_AlreadyEqual_PlanHasNoChanges_ApplyDoesNotCreateBackup()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(preset, target);

        Assert.Equal(ApplyStrategy.ReplaceSameVersion, plan.Strategy);
        Assert.False(plan.ControlsWillBeWritten);
        Assert.False(plan.ConfigLocalWillBeWritten);
        Assert.False(plan.HasChanges);
        Assert.Equal(0, plan.ChangedControlsCount);

        ApplyResult result = ctx.Service.Apply(plan, T0);

        Assert.False(result.Changed);
        Assert.Null(result.Backup);
        Assert.Empty(result.WrittenFiles);
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void DifferentVersion_UsesOverlay_PreservesTargetVersionAndTargetOnlyKeys_AndSkipsMissingKeys()
    {
        using var ctx = new Context();
        string targetText = SampleControls.Create(version: 33, extraLines: 2, gear1Value: "joy2.b4")
            .Replace("mix engine `keyboard.e?0 | semantical.engine?0`", "mix engine `keyboard.q?0 | semantical.engine?0`");
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: false, controlsText: targetText);
        const string presetText = """
SiiNunit
{
input_config : _nameless.9999 {
 version: 32
 config_lines: 12
 config_lines[0]: "device keyboard `sys.keyboard`"
 config_lines[1]: "device joy `di8.'{374D1EA0-0398-11F2-8001-444553540000}|{A30111FF-0000-0000-0000-504944564944}'`"
 config_lines[2]: "device joy2 `di8.'{A6BFD9D0-0398-11F2-8002-444553540000}|{324511FF-0000-0000-0000-504944564944}'`"
 config_lines[3]: "input j_steer `joy2.x`"
 config_lines[4]: "input j_throttle `joy.y`"
 config_lines[5]: "constant c_steer_dz 0.030000"
 config_lines[6]: "constant c_ff_gain 5.000000"
 config_lines[7]: "mix steering `memory(j_steer_c?1, normalize(j_steer?0))`"
 config_lines[8]: "mix engine `keyboard.e?0 | semantical.engine?0`"
 config_lines[9]: "mix gear1 `joy2.b23?0 | semantical.gear1?0`"
 config_lines[10]: "mix novo_do_preset `joy2.b7?0`"
 config_lines[11]: "mix outro_novo `joy2.b8?0`"
}

}
""";
        ControlPreset preset = ctx.Store.Create("Overlay", presetText, "Teste", MathuesHex, "1.62.4.2", new Dictionary<string, string>(), new Dictionary<string, string>(), []);
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(
            preset,
            target,
            [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Pedals(DeviceFixtures.PedalsMovedInstance)]);

        Assert.Equal(ApplyStrategy.OverlayDifferentVersion, plan.Strategy);
        Assert.Equal(2, plan.SkippedPresetKeys);
        Assert.Equal(5, plan.ChangedControlsCount); // 2 GUIDs + zona morta + engine + gear1
        Assert.True(plan.ControlsWillBeWritten);
        Assert.Contains(plan.Warnings, w => w.Contains("2 bindings do preset não existem"));
        Assert.All(plan.Devices, d => Assert.Equal(RemapStatus.Updated, d.Status));

        ctx.Service.Apply(plan, T0);

        string applied = File.ReadAllText(Path.Combine(target.DirectoryPath, "controls.sii"));
        ControlsDocument document = ControlsParser.Parse(applied);
        Assert.Equal(33, document.Version);
        Assert.Equal(12, document.Lines.Count);
        Assert.Equal("keyboard.e?0 | semantical.engine?0", document.Find("mix", "engine")!.Expression);
        Assert.Equal("joy2.b23?0 | semantical.gear1?0", document.Find("mix", "gear1")!.Expression);
        Assert.Equal("keyboard.key0?0", document.Find("mix", "custom0")!.Expression);
        Assert.Equal("keyboard.key1?0", document.Find("mix", "custom1")!.Expression);
        Assert.Null(document.Find("mix", "novo_do_preset"));
        Assert.Equal(0.03, document.GetConstantAsDouble("c_steer_dz"));
        Assert.Equal(DeviceFixtures.PedalsMovedInstance, document.Devices[0].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, document.Devices[1].InstanceGuid);
        Assert.Contains(" version: 33", applied);
    }

    [Fact]
    public void DeviceMovedUsb_UpdatesGuidsInAppliedFile()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: false, withConfigLocal: true);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(preset, target, [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Pedals()]);

        Assert.Equal(ApplyStrategy.NewFile, plan.Strategy);
        Assert.Empty(plan.Warnings);
        DeviceRemapStatus wheel = plan.Devices.Single(d => d.Slot == "joy2");
        Assert.Equal(RemapStatus.Updated, wheel.Status);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, wheel.EffectiveInstanceGuid);

        ctx.Service.Apply(plan, T0);
        ControlsDocument applied = ControlsParser.Parse(File.ReadAllText(Path.Combine(target.DirectoryPath, "controls.sii")));

        Assert.Equal(DeviceFixtures.PedalsInstance, applied.Devices[0].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, applied.Devices[1].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelProduct, applied.Devices[1].ProductGuid);
    }

    [Fact]
    public void MissingOrAmbiguousDevices_ProduceWarningsAndKeepOriginalGuids()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: false, withConfigLocal: true);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);
        string secondWheel = "{C6BFD9D0-0398-11F2-8005-444553540000}";

        ApplyPlan plan = ctx.Plan(preset, target, [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Wheel(secondWheel)]);

        DeviceRemapStatus pedals = plan.Devices.Single(d => d.Slot == "joy");
        DeviceRemapStatus wheel = plan.Devices.Single(d => d.Slot == "joy2");
        Assert.Equal(RemapStatus.NotFound, pedals.Status);
        Assert.Equal(RemapStatus.Ambiguous, wheel.Status);
        Assert.Contains(plan.Warnings, w => w.Contains("joy") && w.Contains("não está conectado"));
        Assert.Contains(plan.Warnings, w => w.Contains("mesmo ID de produto"));
        Assert.Equal(DeviceFixtures.PedalsInstance, pedals.EffectiveInstanceGuid);
        Assert.Equal(DeviceFixtures.WheelInstance, wheel.EffectiveInstanceGuid);

        ctx.Service.Apply(plan, T0);
        ControlsDocument applied = ControlsParser.Parse(File.ReadAllText(Path.Combine(target.DirectoryPath, "controls.sii")));
        Assert.Equal(DeviceFixtures.PedalsInstance, applied.Devices[0].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelInstance, applied.Devices[1].InstanceGuid);
    }

    [Fact]
    public void DeviceScanError_ProducesSingleWarning()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: false, withConfigLocal: true);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(preset, target, [], deviceScanError: "DirectInput indisponível");

        Assert.Single(plan.Warnings);
        Assert.Contains("DirectInput indisponível", plan.Warnings[0]);
        Assert.All(plan.Devices, d => Assert.Equal(RemapStatus.NotFound, d.Status));
    }

    [Fact]
    public void GameRunning_BlocksApplyAndWritesNothing()
    {
        using var ctx = new Context();
        string originalLocal = TestPaths.ReadFixture("config_local-real.cfg").Replace("uset g_trans \"2\"", "uset g_trans \"1\"");
        string dir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true, configLocalText: originalLocal);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);
        ctx.Probe.SetRunning(true);

        ApplyPlan plan = ctx.Plan(preset, target);

        Assert.True(plan.GameRunningAtPreview);
        GameRunningException ex = Assert.Throws<GameRunningException>(() => ctx.Service.Apply(plan, T0));
        Assert.Contains("Feche o jogo", ex.Message);
        Assert.Equal(originalLocal, File.ReadAllText(Path.Combine(dir, "config_local.cfg")));
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void GameOpenedAfterPreview_BlocksApplyAndWritesNothing()
    {
        using var ctx = new Context();
        string localChanged = TestPaths.ReadFixture("config_local-real.cfg").Replace("uset g_trans \"2\"", "uset g_trans \"1\"");
        string dir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true, configLocalText: localChanged);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);
        ApplyPlan plan = ctx.Plan(preset, target);
        Assert.True(plan.HasChanges);

        ctx.Probe.SetRunning(true);
        Assert.Throws<GameRunningException>(() => ctx.Service.Apply(plan, T0));

        Assert.Equal(localChanged, File.ReadAllText(Path.Combine(dir, "config_local.cfg")));
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void FileChangedAfterPreview_ThrowsConflictAndDoesNotOverwrite()
    {
        using var ctx = new Context();
        string localChanged = TestPaths.ReadFixture("config_local-real.cfg").Replace("uset g_trans \"2\"", "uset g_trans \"1\"");
        string dir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true, configLocalText: localChanged);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);
        ApplyPlan plan = ctx.Plan(preset, target);
        Assert.True(plan.HasChanges);
        string localPath = Path.Combine(dir, "config_local.cfg");
        string changed = File.ReadAllText(localPath) + "\r\nuset outro \"1\"\r\n";
        File.WriteAllText(localPath, changed);

        ApplyConflictException ex = Assert.Throws<ApplyConflictException>(() => ctx.Service.Apply(plan, T0));

        Assert.Contains("mudaram depois que a prévia", ex.Message);
        Assert.Equal(changed, File.ReadAllText(localPath));
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void InvalidTargetControls_IsReplacedWithBackup_AndRestoreBringsItBack()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true, controlsText: "arquivo corrompido");
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);
        Assert.False(target.ControlsValid);

        ApplyPlan plan = ctx.Plan(preset, target);

        Assert.Equal(ApplyStrategy.ReplaceInvalid, plan.Strategy);
        Assert.True(plan.ControlsWillBeWritten);
        Assert.Contains(plan.Warnings, w => w.Contains("não pôde ser lido"));

        ApplyResult result = ctx.Service.Apply(plan, T0);

        string controlsPath = Path.Combine(dir, "controls.sii");
        Assert.True(ControlsParser.Parse(File.ReadAllText(controlsPath)).Version == 32);
        BackupManifest manifest = result.Backup!;
        BackupFileEntry entry = manifest.Files.Single(f => f.FileName == "controls.sii");
        Assert.True(entry.ExistedBefore);
        Assert.Equal("arquivo corrompido", File.ReadAllText(ctx.Backups.GetBackupFilePath(manifest, entry)));

        ctx.Service.RestoreBackup(manifest, T0.AddMinutes(1));
        Assert.Equal("arquivo corrompido", File.ReadAllText(controlsPath));
    }

    [Fact]
    public void OptionalDrivingSettings_AreAppliedOnlyWhenChosen_AndOnlyAidKeysChange()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: false, withConfigLocal: false);
        ControlPreset preset = ctx.CreateRealPreset(withDriving: true);
        Ets2Profile target = ctx.Profile(MathuesHex);
        string configPath = Path.Combine(ctx.Fake.Home, "config.cfg");
        string originalConfig = File.ReadAllText(configPath);

        ApplyPlan withoutDriving = ctx.Plan(preset, target, includeDriving: false);
        Assert.False(withoutDriving.ConfigCfgWillBeWritten);
        Assert.Null(withoutDriving.NewConfigText);
        Assert.DoesNotContain(withoutDriving.Files, f => f.FileName == "config.cfg");

        // Muda um aid no config.cfg real para o preset ter o que alterar.
        string modifiedConfig = originalConfig
            .Replace("uset g_abs \"1\"", "uset g_abs \"0\"")
            .Replace("uset g_anti_slip \"1\"", "uset g_anti_slip \"0\"");
        File.WriteAllText(configPath, modifiedConfig);

        ApplyPlan plan = ctx.Plan(preset, target, includeDriving: true);

        Assert.True(plan.ConfigCfgWillBeWritten);
        Assert.Equal(2, plan.ChangedDrivingKeys.Count());
        Assert.Contains(plan.ChangedDrivingKeys, c => c.Key == "g_abs" && c.OldValue == "0" && c.NewValue == "1");
        Assert.Contains(plan.ChangedDrivingKeys, c => c.Key == "g_anti_slip" && c.OldValue == "0" && c.NewValue == "1");
        Assert.Contains(plan.Files, f => f.FileName == "config.cfg" && f.WillWrite);

        ApplyResult result = ctx.Service.Apply(plan, T0);

        string updatedConfig = File.ReadAllText(configPath);
        Assert.Contains("uset g_abs \"1\"", updatedConfig);
        Assert.Contains("uset g_anti_slip \"1\"", updatedConfig);
        // Nenhuma chave fora dos aids de condução é alterada (gráficos, áudio, etc. continuam iguais).
        Dictionary<string, string> originalUnknown = ConfigFile.ExtractKeys(modifiedConfig, ["r_scale_x", "s_master_volume", "g_lang_init", "g_game_version"]);
        Dictionary<string, string> updatedUnknown = ConfigFile.ExtractKeys(updatedConfig, ["r_scale_x", "s_master_volume", "g_lang_init", "g_game_version"]);
        Assert.Equal(originalUnknown, updatedUnknown);
        BackupFileEntry configEntry = result.Backup!.Files.Single(f => f.Scope == BackupScope.Home);
        Assert.True(configEntry.ExistedBefore);
        Assert.Equal("config.cfg", configEntry.FileName);
        Assert.Equal("home_config.cfg", configEntry.BackupFileName);

        ctx.Service.RestoreBackup(result.Backup!, T0.AddMinutes(1));
        Assert.Equal(modifiedConfig, File.ReadAllText(configPath));
    }

    [Fact]
    public void Apply_ControlsSameButConfigChanges_BacksUpOnlyConfigLocal()
    {
        using var ctx = new Context();
        string localChanged = TestPaths.ReadFixture("config_local-real.cfg").Replace("uset g_trans \"2\"", "uset g_trans \"1\"");
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true, configLocalText: localChanged);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);

        ApplyPlan plan = ctx.Plan(preset, target);

        Assert.False(plan.ControlsWillBeWritten);
        Assert.True(plan.ConfigLocalWillBeWritten);

        ApplyResult result = ctx.Service.Apply(plan, T0);

        Assert.Equal(["config_local.cfg"], result.WrittenFiles);
        Assert.Single(result.Backup!.Files);
        Assert.Equal("config_local.cfg", result.Backup!.Files[0].FileName);
    }

    [Fact]
    public void RestoreBackup_WhenGameRunning_IsBlocked()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, withConfigLocal: true);
        ControlPreset preset = ctx.CreateRealPreset();
        Ets2Profile target = ctx.Profile(MathuesHex);
        ApplyPlan plan = ctx.Plan(preset, target);
        // Cria uma diferença real para haver backup.
        string localPath = Path.Combine(dir, "config_local.cfg");
        File.WriteAllText(localPath, File.ReadAllText(localPath).Replace("uset g_trans \"2\"", "uset g_trans \"1\""));
        plan = ctx.Plan(preset, target);
        ApplyResult applied = ctx.Service.Apply(plan, T0);
        ctx.Probe.SetRunning(true);

        Assert.Throws<GameRunningException>(() => ctx.Service.RestoreBackup(applied.Backup!, T0.AddMinutes(1)));
        Assert.Contains("uset g_trans \"2\"", File.ReadAllText(localPath));
    }
}
