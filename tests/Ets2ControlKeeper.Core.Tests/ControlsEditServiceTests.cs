using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Services;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Tests;

public class ControlsEditServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);
    private const string MathuesHex = "4D617468756573";

    private sealed class Context : IDisposable
    {
        private readonly TempFolder _appData = new();

        public Context()
        {
            Fake = new FakeEts2Home();
            Backups = new BackupStore(_appData.Combine("Backups"));
            Probe = new FixedGameProcessProbe(false);
            Planner = new ControlsEditPlanner();
            Service = new ControlsEditService(Backups, Probe);
            Restorer = new ApplyService(Backups, Probe);
        }

        public FakeEts2Home Fake { get; }

        public BackupStore Backups { get; }

        public FixedGameProcessProbe Probe { get; }

        public ControlsEditPlanner Planner { get; }

        public ControlsEditService Service { get; }

        public ApplyService Restorer { get; }

        public Ets2Profile Profile(string hex = FakeEts2Home.DragoulHex) =>
            Ets2ProfileScanner.Scan(Fake.Home).Profiles.Single(p => p.Id == hex && p.Kind == Ets2ProfileKind.SteamCloud);

        public ControlsEditPlan Plan(
            Ets2Profile target,
            IReadOnlyList<BindingEdit> edits,
            IReadOnlyList<InputDeviceInfo>? devices = null,
            IReadOnlyList<AxisEdit>? axisEdits = null)
        {
            ProfileControlsLoad load = Planner.LoadProfile(target);
            return Planner.BuildPlan(target, load.Sha256, edits, devices ?? DeviceFixtures.Both(), Probe.IsRunning(), axisEdits: axisEdits);
        }

        public void Dispose()
        {
            Fake.Dispose();
            _appData.Dispose();
        }
    }

    [Fact]
    public void Apply_WritesOnlyControls_CreatesBackup_AndRestoreRoundTripsExactly()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        string controlsPath = Path.Combine(dir, "controls.sii");
        string configLocalPath = Path.Combine(dir, "config_local.cfg");
        byte[] originalBytes = File.ReadAllBytes(controlsPath);
        byte[] originalConfigBytes = File.ReadAllBytes(configLocalPath);
        Ets2Profile profile = ctx.Profile();
        ControlsEditPlan plan = ctx.Plan(
            profile,
            [new BindingEdit("engine", PhysicalToken.Button("joy2", 17)), new BindingEdit("gear1", PhysicalToken.Button("joy2", 5))]);

        ControlsEditResult result = ctx.Service.Apply(plan, T0);

        Assert.True(result.Changed);
        Assert.Equal(["controls.sii"], result.WrittenFiles);
        Assert.NotNull(result.Backup);
        BackupManifest manifest = result.Backup!;
        Assert.Equal("Mapear controles", manifest.Reason);
        Assert.Equal("Draghoul", manifest.TargetProfileName);
        Assert.Equal(Ets2ProfileKind.SteamCloud, manifest.TargetProfileKind);
        Assert.Equal(plan.Summary, manifest.StrategyDescription);
        BackupFileEntry entry = Assert.Single(manifest.Files);
        Assert.Equal("controls.sii", entry.FileName);
        Assert.True(entry.ExistedBefore);
        Assert.Equal("controls.sii", entry.BackupFileName);
        Assert.Null(manifest.PresetId);

        string writtenText = TextFile.ReadText(controlsPath);
        Assert.Equal(plan.NewControlsText, writtenText);
        ControlsDocument written = ControlsParser.Parse(writtenText);
        Assert.Equal(32, written.Version);
        Assert.Equal("joy2.b17?0 | keyboard.e?0 | semantical.engine?0", written.Find("mix", "engine")!.Expression);
        Assert.Equal("joy2.b5?0 | semantical.gear1?0", written.Find("mix", "gear1")!.Expression);
        Assert.Equal(originalConfigBytes, File.ReadAllBytes(configLocalPath));

        // O arquivo original só difere nas duas linhas editadas (quebras de linha e restante preservados).
        ControlsDocument original = ControlsParser.Parse(System.Text.Encoding.UTF8.GetString(originalBytes));
        Assert.Equal(original.NewLine, written.NewLine);
        int differentLines = original.Lines.Count(l => !string.Equals(l.Content, written.ByKey[l.LogicalKey].Content, StringComparison.Ordinal));
        Assert.Equal(2, differentLines);

        // O backup aparece na lista da aba Backups e pode ser restaurado pelo fluxo normal.
        BackupManifest listed = Assert.Single(ctx.Backups.List());
        Assert.Equal(manifest.Id, listed.Id);
        Assert.NotNull(ctx.Backups.GetBackupFilePath(listed, listed.Files[0]));

        RestoreResult restored = ctx.Restorer.RestoreBackup(listed, T0.AddMinutes(5));
        Assert.True(restored.Changed);
        Assert.Contains("controls.sii", restored.RestoredFiles);
        Assert.Equal(originalBytes, File.ReadAllBytes(controlsPath));
        Assert.Equal(2, ctx.Backups.List().Count);
    }

    [Fact]
    public void Apply_AxisEdit_WritesOnlyInputLine_KeepsMixExpressions_AndRestoreRoundTrips()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        string controlsPath = Path.Combine(dir, "controls.sii");
        byte[] originalBytes = File.ReadAllBytes(controlsPath);
        Ets2Profile profile = ctx.Profile();
        ControlsEditPlan plan = ctx.Plan(
            profile,
            [],
            axisEdits: [new AxisEdit("j_brake", PhysicalToken.Axis("joy2", "rz")), new AxisEdit("j_throttle", PhysicalToken.Axis("joy2", "ry"))]);
        Assert.Equal(2, plan.ChangedAxisBindingsCount);
        Assert.Empty(plan.Changes);

        ControlsEditResult result = ctx.Service.Apply(plan, T0);

        Assert.True(result.Changed);
        Assert.Equal("Mapear controles", result.Backup!.Reason);
        ControlsDocument written = ControlsParser.Parse(TextFile.ReadText(controlsPath));
        Assert.Equal("joy2.ry", written.Find("input", "j_throttle")!.Expression);
        Assert.Equal("joy2.rz", written.Find("input", "j_brake")!.Expression);
        Assert.Equal("joy2.x", written.Find("input", "j_steer")!.Expression);
        Assert.Equal("joy.x", written.Find("input", "j_clutch")!.Expression);

        ControlsDocument original = ControlsParser.Parse(System.Text.Encoding.UTF8.GetString(originalBytes));
        var changedKeys = original.Lines
            .Where(l => !string.Equals(l.Content, written.ByKey[l.LogicalKey].Content, StringComparison.Ordinal))
            .Select(l => l.LogicalKey)
            .ToList();
        Assert.Equal(["input:j_throttle", "input:j_brake"], changedKeys);
        Assert.Equal(original.Find("mix", "steering")!.Content, written.Find("mix", "steering")!.Content);
        Assert.Equal(original.Find("mix", "aforward")!.Content, written.Find("mix", "aforward")!.Content);
        Assert.Equal(original.Find("constant", "c_jithrottle")!.Content, written.Find("constant", "c_jithrottle")!.Content);

        RestoreResult restored = ctx.Restorer.RestoreBackup(result.Backup, T0.AddMinutes(5));
        Assert.True(restored.Changed);
        Assert.Equal(originalBytes, File.ReadAllBytes(controlsPath));
    }

    [Fact]
    public void Apply_WithNoChanges_DoesNotWriteOrCreateBackup()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        byte[] before = File.ReadAllBytes(Path.Combine(dir, "controls.sii"));
        Ets2Profile profile = ctx.Profile();
        ControlsEditPlan plan = ctx.Plan(profile, [new BindingEdit("gearsel1tgl", PhysicalToken.Button("joy2", 16))]);
        Assert.False(plan.HasChanges);

        ControlsEditResult result = ctx.Service.Apply(plan, T0);

        Assert.False(result.Changed);
        Assert.Null(result.Backup);
        Assert.Empty(result.WrittenFiles);
        Assert.Empty(ctx.Backups.List());
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(dir, "controls.sii")));
    }

    [Fact]
    public void Apply_WhenGameIsRunning_IsBlockedAndWritesNothing()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        string controlsPath = Path.Combine(dir, "controls.sii");
        byte[] before = File.ReadAllBytes(controlsPath);
        Ets2Profile profile = ctx.Profile();
        ControlsEditPlan plan = ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))]);
        ctx.Probe.SetRunning(true);

        GameRunningException ex = Assert.Throws<GameRunningException>(() => ctx.Service.Apply(plan, T0));

        Assert.Contains("Feche o jogo", ex.Message);
        Assert.Equal(before, File.ReadAllBytes(controlsPath));
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void Apply_WhenFileChangedAfterPlan_ThrowsConflictAndDoesNotOverwrite()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        string controlsPath = Path.Combine(dir, "controls.sii");
        Ets2Profile profile = ctx.Profile();
        ControlsEditPlan plan = ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))]);
        string altered = File.ReadAllText(controlsPath).Replace("keyboard.e?0 | semantical.engine?0", "keyboard.q?0 | semantical.engine?0");
        File.WriteAllText(controlsPath, altered);

        ApplyConflictException ex = Assert.Throws<ApplyConflictException>(() => ctx.Service.Apply(plan, T0));

        Assert.Contains("mudou depois", ex.Message);
        Assert.Equal(altered, File.ReadAllText(controlsPath));
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void Apply_WhenProfileFolderDisappeared_ThrowsConflict()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        Ets2Profile profile = ctx.Profile();
        ControlsEditPlan plan = ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))]);
        Directory.Delete(dir, recursive: true);

        ApplyConflictException ex = Assert.Throws<ApplyConflictException>(() => ctx.Service.Apply(plan, T0));

        Assert.Contains("não existe mais", ex.Message);
        Assert.Empty(ctx.Backups.List());
    }

    [Fact]
    public void MultipleSequentialEdits_CanBeRestoredToOriginalState()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        string controlsPath = Path.Combine(dir, "controls.sii");
        byte[] original = File.ReadAllBytes(controlsPath);

        Ets2Profile profile = ctx.Profile();
        ControlsEditResult first = ctx.Service.Apply(
            ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))]),
            T0);
        ControlsEditResult second = ctx.Service.Apply(
            ctx.Plan(profile, [new BindingEdit("horn", PhysicalToken.PointOfView("joy2", 1, "down")), new BindingEdit("engine", null)]),
            T0.AddMinutes(1));

        ControlsDocument current = ControlsParser.Parse(TextFile.ReadText(controlsPath));
        Assert.Equal("keyboard.e?0 | semantical.engine?0", current.Find("mix", "engine")!.Expression);
        Assert.Equal("joy2.pov1_down?0 | keyboard.h?0 | semantical.horn?0", current.Find("mix", "horn")!.Expression);

        ctx.Restorer.RestoreBackup(second.Backup!, T0.AddMinutes(2));
        ControlsDocument afterSecondRestore = ControlsParser.Parse(TextFile.ReadText(controlsPath));
        Assert.Equal("joy2.b17?0 | keyboard.e?0 | semantical.engine?0", afterSecondRestore.Find("mix", "engine")!.Expression);
        Assert.Equal("keyboard.h?0 | semantical.horn?0", afterSecondRestore.Find("mix", "horn")!.Expression);

        ctx.Restorer.RestoreBackup(first.Backup!, T0.AddMinutes(3));
        Assert.Equal(original, File.ReadAllBytes(controlsPath));
        Assert.Equal(4, ctx.Backups.List().Count);
    }
}
