using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Tests;

public class ControlsEditPlannerTests
{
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
        }

        public FakeEts2Home Fake { get; }

        public BackupStore Backups { get; }

        public FixedGameProcessProbe Probe { get; }

        public ControlsEditPlanner Planner { get; }

        public ControlsEditService Service { get; }

        public Ets2Profile Profile(string hex = FakeEts2Home.DragoulHex, Ets2ProfileKind kind = Ets2ProfileKind.SteamCloud) =>
            Ets2ProfileScanner.Scan(Fake.Home).Profiles.Single(p => p.Id == hex && p.Kind == kind);

        public ControlsEditPlan Plan(
            Ets2Profile target,
            IReadOnlyList<BindingEdit> edits,
            IReadOnlyList<InputDeviceInfo>? devices = null,
            string? expectedHash = null,
            string? deviceScanError = null,
            IReadOnlyList<AxisEdit>? axisEdits = null)
        {
            ProfileControlsLoad load = Planner.LoadProfile(target);
            return Planner.BuildPlan(
                target,
                expectedHash ?? load.Sha256,
                edits,
                devices ?? DeviceFixtures.Both(),
                Probe.IsRunning(),
                deviceScanError,
                axisEdits);
        }

        public void Dispose()
        {
            Fake.Dispose();
            _appData.Dispose();
        }
    }

    [Fact]
    public void SetBinding_AddsJoystickTerm_PreservesKeyboardAndSemantical_AndOnlyChangesTargetLine()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan plan = ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 10))]);

        Assert.True(plan.HasChanges);
        Assert.True(plan.ControlsWillBeWritten);
        Assert.Equal(32, plan.ResultingControlsVersion);
        Assert.Empty(plan.Warnings);
        BindingChange change = Assert.Single(plan.ChangedBindings);
        Assert.Equal("engine", change.Action);
        Assert.Equal("Ligar/desligar motor", change.Label);
        Assert.Equal("keyboard.e?0 | semantical.engine?0", change.OldExpression);
        Assert.Equal("joy2.b10?0 | keyboard.e?0 | semantical.engine?0", change.NewExpression);
        Assert.Empty(change.OldTokens);
        Assert.Equal(PhysicalToken.Button("joy2", 10), change.NewToken);
        Assert.Contains("joy2.b10", change.Summary);
        Assert.Equal("1 vínculo alterado no controls.sii (v32)", plan.Summary);

        ControlsDocument before = ControlsParser.Parse(TextFile.ReadText(Path.Combine(profile.DirectoryPath, "controls.sii")));
        ControlsDocument after = ControlsParser.Parse(plan.NewControlsText);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.Lines.Count, after.Lines.Count);
        var changedKeys = new List<string>();
        foreach (ControlsLine line in before.Lines)
        {
            if (!string.Equals(line.Content, after.ByKey[line.LogicalKey].Content, StringComparison.Ordinal))
            {
                changedKeys.Add(line.LogicalKey);
            }
        }

        Assert.Equal(["mix:engine"], changedKeys);
        Assert.Equal("joy2.b10?0 | keyboard.e?0 | semantical.engine?0", after.Find("mix", "engine")!.Expression);
        Assert.Equal(before.Find("mix", "gear1")!.Content, after.Find("mix", "gear1")!.Content);
        Assert.Equal(before.Devices[1].InstanceGuid, after.Devices[1].InstanceGuid);

        // Botão já usado por outra ação gera aviso de conflito, mas é aplicado.
        ControlsEditPlan conflict = ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))]);
        string duplicate = Assert.Single(conflict.Warnings);
        Assert.Contains("joy2.b17", duplicate);
        Assert.Contains("Marcha 2", duplicate);
    }

    [Fact]
    public void ChangeExistingBinding_ReplacesOldToken_AndClearRemovesOnlyPhysicalTokens()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan change = ctx.Plan(profile, [new BindingEdit("gear1", PhysicalToken.Button("joy2", 5))]);
        BindingChange gear1 = Assert.Single(change.ChangedBindings);
        Assert.Equal("joy2.b23?0 | semantical.gear1?0", gear1.OldExpression);
        Assert.Equal("joy2.b5?0 | semantical.gear1?0", gear1.NewExpression);
        Assert.Equal("joy2.b23", Assert.Single(gear1.OldTokens).Binding);
        Assert.Contains("trocar Botão 23", gear1.Summary);

        ControlsEditPlan clearGearSel = ctx.Plan(profile, [new BindingEdit("gearsel1tgl", null)]);
        BindingChange gearSel = Assert.Single(clearGearSel.ChangedBindings);
        Assert.Equal("semantical.gearsel1tgl?0", gearSel.NewExpression);
        Assert.Null(gearSel.NewToken);
        Assert.Contains("remover Botão 16", gearSel.Summary);

        ControlsDocument after = ControlsParser.Parse(clearGearSel.NewControlsText);
        Assert.Equal("semantical.gearsel1tgl?0", after.Find("mix", "gearsel1tgl")!.Expression);
    }

    [Fact]
    public void NoOpEdits_ProducePlanWithoutChanges()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan same = ctx.Plan(profile, [new BindingEdit("gearsel1tgl", PhysicalToken.Button("joy2", 16))]);
        Assert.False(same.HasChanges);
        Assert.False(same.ControlsWillBeWritten);
        Assert.Empty(same.ChangedBindings);
        BindingChange change = Assert.Single(same.Changes);
        Assert.False(change.Changed);
        Assert.Equal("joy2.b16?0 | semantical.gearsel1tgl?0", change.NewExpression);

        ControlsEditPlan clearEmpty = ctx.Plan(profile, [new BindingEdit("engine", null)]);
        Assert.False(clearEmpty.HasChanges);
        Assert.False(Assert.Single(clearEmpty.Changes).Changed);

        ControlsEditPlan noEdits = ctx.Plan(profile, []);
        Assert.False(noEdits.HasChanges);
        Assert.Equal("0 vínculos alterados no controls.sii (v32)", noEdits.Summary);
    }

    [Fact]
    public void ComplexOrUnknownOrDuplicateActions_ThrowMappingValidation()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);
        PhysicalToken b1 = PhysicalToken.Button("joy2", 1);

        MappingValidationException complex = Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit("steering", b1)]));
        Assert.Contains("composta", complex.Message);

        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit("clutch", b1)]));
        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit("acao_que_nao_existe", b1)]));
        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit("engine", b1), new BindingEdit("engine", PhysicalToken.Button("joy2", 2))]));
        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Axis("joy2", "x"))]));
        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit(" ", b1)]));
    }

    [Fact]
    public void DeviceMovedUsb_UpdatesGuids_AndWarnsAboutMissingOrAmbiguousDevices()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);
        PhysicalToken b17 = PhysicalToken.Button("joy2", 17);

        ControlsEditPlan moved = ctx.Plan(
            profile,
            [new BindingEdit("engine", b17)],
            [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Pedals(DeviceFixtures.PedalsMovedInstance)]);
        Assert.Equal(RemapStatus.Updated, moved.Devices.Single(d => d.Slot == "joy2").Status);
        Assert.Equal(RemapStatus.Updated, moved.Devices.Single(d => d.Slot == "joy").Status);
        Assert.Equal(2, moved.UpdatedGuids.Count());
        Assert.Equal("1 vínculo alterado no controls.sii (v32), 2 GUIDs de dispositivo atualizados", moved.Summary);
        ControlsDocument updated = ControlsParser.Parse(moved.NewControlsText);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, updated.Devices.Single(d => d.Slot == "joy2").InstanceGuid);
        Assert.Equal(DeviceFixtures.PedalsMovedInstance, updated.Devices.Single(d => d.Slot == "joy").InstanceGuid);
        Assert.Equal("joy2.b17?0 | keyboard.e?0 | semantical.engine?0", updated.Find("mix", "engine")!.Expression);

        ControlsEditPlan missing = ctx.Plan(profile, [new BindingEdit("engine", b17)], []);
        Assert.All(missing.Devices, d => Assert.Equal(RemapStatus.NotFound, d.Status));
        Assert.Contains(missing.Warnings, w => w.Contains("joy2") && w.Contains("não está conectado"));
        Assert.Contains(missing.Warnings, w => w.Contains("joy") && w.Contains("não está conectado"));
        ControlsDocument kept = ControlsParser.Parse(missing.NewControlsText);
        Assert.Equal(DeviceFixtures.WheelInstance, kept.Devices.Single(d => d.Slot == "joy2").InstanceGuid);

        string secondWheel = "{C6BFD9D0-0398-11F2-8005-444553540000}";
        ControlsEditPlan ambiguous = ctx.Plan(
            profile,
            [new BindingEdit("engine", b17)],
            [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Wheel(secondWheel), DeviceFixtures.Pedals()]);
        Assert.Equal(RemapStatus.Ambiguous, ambiguous.Devices.Single(d => d.Slot == "joy2").Status);
        Assert.Equal(RemapStatus.Same, ambiguous.Devices.Single(d => d.Slot == "joy").Status);
        Assert.Contains(ambiguous.Warnings, w => w.Contains("mesmo ID de produto") && w.Contains("joy2"));
        ControlsDocument notRemapped = ControlsParser.Parse(ambiguous.NewControlsText);
        Assert.Equal(DeviceFixtures.WheelInstance, notRemapped.Devices.Single(d => d.Slot == "joy2").InstanceGuid);
    }

    [Fact]
    public void DeviceScanError_ProducesSingleWarning_AndKeepsGuids()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan plan = ctx.Plan(
            profile,
            [new BindingEdit("engine", PhysicalToken.Button("joy2", 10))],
            [],
            deviceScanError: "DirectInput indisponível");

        Assert.Single(plan.Warnings);
        Assert.Contains("DirectInput indisponível", plan.Warnings[0]);
        Assert.All(plan.Devices, d => Assert.Equal(RemapStatus.NotFound, d.Status));
        ControlsDocument after = ControlsParser.Parse(plan.NewControlsText);
        Assert.Equal(DeviceFixtures.WheelInstance, after.Devices.Single(d => d.Slot == "joy2").InstanceGuid);
    }

    [Fact]
    public void EmptyEdits_WithMovedDevice_StillUpdatesGuidOnly()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan plan = ctx.Plan(
            profile,
            [],
            [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Pedals()]);

        Assert.True(plan.HasChanges);
        Assert.Equal(0, plan.ChangedBindingsCount);
        Assert.Single(plan.UpdatedGuids);
        Assert.Equal("0 vínculos alterados no controls.sii (v32), 1 GUID de dispositivo atualizado", plan.Summary);
        ControlsDocument after = ControlsParser.Parse(plan.NewControlsText);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, after.Devices.Single(d => d.Slot == "joy2").InstanceGuid);
    }

    [Fact]
    public void SameTokenAssignedToTwoActions_ProducesDuplicateWarning()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);
        PhysicalToken b5 = PhysicalToken.Button("joy2", 5);

        ControlsEditPlan plan = ctx.Plan(
            profile,
            [new BindingEdit("engine", b5), new BindingEdit("horn", b5), new BindingEdit("gear1", b5)]);

        Assert.Equal(3, plan.ChangedBindingsCount);
        string warning = Assert.Single(plan.Warnings);
        Assert.Contains("joy2.b5", warning);
        Assert.Contains("Ligar/desligar motor (engine)", warning);
        Assert.Contains("Buzina (horn)", warning);
        Assert.Contains("Marcha 1 (gear1)", warning);
    }

    [Fact]
    public void StaleExpectedHash_ThrowsConflict()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        Assert.Throws<ApplyConflictException>(() =>
            ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))], expectedHash: "0000"));
    }

    [Fact]
    public void LoadProfile_ReportsValidInvalidAndMissingControls()
    {
        using var ctx = new Context();
        string validDir = ctx.Fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        string invalidDir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true, controlsText: "arquivo corrompido");
        const string noControlsHex = "53656D436F6E74726F6C6573";
        ctx.Fake.AddSteamProfile(noControlsHex, withControls: false);

        Ets2Profile valid = ctx.Profile(FakeEts2Home.DragoulHex);
        ProfileControlsLoad ok = ctx.Planner.LoadProfile(valid);
        Assert.True(ok.IsValid);
        Assert.Equal(32, ok.Document!.Version);
        Assert.Equal(TextFile.TryComputeSha256(Path.Combine(validDir, "controls.sii")), ok.Sha256);
        Assert.Null(ok.Error);

        ProfileControlsLoad bad = ctx.Planner.LoadProfile(ctx.Profile(MathuesHex));
        Assert.False(bad.IsValid);
        Assert.Null(bad.Document);
        Assert.Contains("inválido", bad.Error);
        Assert.NotNull(TextFile.TryComputeSha256(Path.Combine(invalidDir, "controls.sii")));

        ProfileControlsLoad missing = ctx.Planner.LoadProfile(ctx.Profile(noControlsHex));
        Assert.False(missing.IsValid);
        Assert.Contains("ainda não tem controls.sii", missing.Error);

        Directory.Delete(validDir, recursive: true);
        ProfileControlsLoad gone = ctx.Planner.LoadProfile(valid);
        Assert.False(gone.IsValid);
        Assert.Contains("não existe mais", gone.Error);
    }

    [Fact]
    public void DescribeDevices_ReportsConnectedSame()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);
        ProfileControlsLoad load = ctx.Planner.LoadProfile(profile);

        IReadOnlyList<DeviceRemapStatus> devices = ctx.Planner.DescribeDevices(load.Document!, DeviceFixtures.Both());

        Assert.Equal(2, devices.Count);
        Assert.All(devices, d => Assert.Equal(RemapStatus.Same, d.Status));
        Assert.Equal("PXN-V10 Wheel", devices.Single(d => d.Slot == "joy2").DisplayName);
    }

    [Fact]
    public void GameRunning_IsRecordedInPlan()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);
        ctx.Probe.SetRunning(true);

        ControlsEditPlan plan = ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Button("joy2", 17))]);

        Assert.True(plan.GameRunningAtPreview);
        Assert.True(plan.HasChanges);
    }

    [Fact]
    public void AxisEdit_ChangesOnlyInputLine_AndPreservesMixExpressionsAndConstants()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);
        ControlsDocument before = ControlsParser.Parse(TextFile.ReadText(Path.Combine(profile.DirectoryPath, "controls.sii")));

        ControlsEditPlan plan = ctx.Plan(
            profile,
            [],
            axisEdits: [new AxisEdit("j_brake", PhysicalToken.Axis("joy2", "rz"))]);

        Assert.True(plan.HasChanges);
        Assert.Equal("1 vínculo alterado no controls.sii (v32)", plan.Summary);
        Assert.Equal(1, plan.ChangedBindingsCount);
        Assert.Empty(plan.ChangedBindings);
        Assert.Empty(plan.Changes);
        AxisChange change = Assert.Single(plan.ChangedAxisBindings);
        Assert.Equal("j_brake", change.InputName);
        Assert.Equal("Freio", change.Label);
        Assert.Equal("joy.z", change.OldExpression);
        Assert.Equal("joy2.rz", change.NewExpression);
        Assert.Equal(PhysicalToken.Axis("joy", "z"), change.OldToken);
        Assert.Equal(PhysicalToken.Axis("joy2", "rz"), change.NewToken);
        Assert.Equal("trocar Eixo Z (joy.z) por Eixo RZ (joy2.rz)", change.Summary);
        Assert.Empty(plan.Warnings);

        ControlsDocument after = ControlsParser.Parse(plan.NewControlsText);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.Lines.Count, after.Lines.Count);
        var changedKeys = before.Lines
            .Where(l => !string.Equals(l.Content, after.ByKey[l.LogicalKey].Content, StringComparison.Ordinal))
            .Select(l => l.LogicalKey)
            .ToList();
        Assert.Equal(["input:j_brake"], changedKeys);
        Assert.Equal("joy2.rz", after.Find("input", "j_brake")!.Expression);
        Assert.Equal("joy2.x", after.Find("input", "j_steer")!.Expression);
        Assert.Equal(before.Find("mix", "abackward")!.Content, after.Find("mix", "abackward")!.Content);
        Assert.Equal(before.Find("mix", "steering")!.Content, after.Find("mix", "steering")!.Content);
        Assert.Equal(before.Find("constant", "c_jibrake")!.Content, after.Find("constant", "c_jibrake")!.Content);
    }

    [Fact]
    public void AxisEdit_ClearNoOpAndEmptyInputs_BehaveCorrectly()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan clear = ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_clutch", null)]);
        AxisChange cleared = Assert.Single(clear.ChangedAxisBindings);
        Assert.Equal(string.Empty, cleared.NewExpression);
        Assert.Null(cleared.NewToken);
        Assert.Contains("remover Eixo X (joy.x)", cleared.Summary);
        ControlsDocument afterClear = ControlsParser.Parse(clear.NewControlsText);
        Assert.Equal(string.Empty, afterClear.Find("input", "j_clutch")!.Expression);

        ControlsEditPlan same = ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_clutch", PhysicalToken.Axis("joy", "x"))]);
        Assert.False(same.HasChanges);
        AxisChange unchanged = Assert.Single(same.AxisChanges);
        Assert.False(unchanged.Changed);
        Assert.Equal("sem alteração", unchanged.Summary);

        // j_look_ud existe vazio no perfil real: limpar não muda nada e atribuir um eixo é permitido pelo planejador.
        ControlsEditPlan clearEmpty = ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_look_ud", null)]);
        Assert.False(clearEmpty.HasChanges);
        ControlsEditPlan fillEmpty = ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_look_ud", PhysicalToken.Axis("joy2", "ry"))]);
        AxisChange added = Assert.Single(fillEmpty.ChangedAxisBindings);
        Assert.Equal("joy2.ry", added.NewExpression);
        Assert.Null(added.OldToken);
        Assert.Contains("adicionar Eixo RY (joy2.ry)", added.Summary);
    }

    [Fact]
    public void AxisEdit_MixedWithButtonEdit_CountsBothAndKeepsStructure()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan plan = ctx.Plan(
            profile,
            [new BindingEdit("engine", PhysicalToken.Button("joy2", 10))],
            axisEdits: [new AxisEdit("j_steer", PhysicalToken.Axis("joy2", "rx"))]);

        Assert.Equal(2, plan.ChangedBindingsCount);
        Assert.Equal("2 vínculos alterados no controls.sii (v32)", plan.Summary);
        Assert.Single(plan.ChangedBindings);
        Assert.Single(plan.ChangedAxisBindings);
        ControlsDocument after = ControlsParser.Parse(plan.NewControlsText);
        Assert.Equal("joy2.b10?0 | keyboard.e?0 | semantical.engine?0", after.Find("mix", "engine")!.Expression);
        Assert.Equal("joy2.rx", after.Find("input", "j_steer")!.Expression);
        Assert.Equal("joy.y", after.Find("input", "j_throttle")!.Expression);
    }

    [Fact]
    public void AxisEdit_DuplicateAxis_ProducesWarning()
    {
        using var ctx = new Context();
        ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        ControlsEditPlan plan = ctx.Plan(
            profile,
            [],
            axisEdits: [new AxisEdit("j_throttle", PhysicalToken.Axis("joy", "x"))]);

        string warning = Assert.Single(plan.Warnings);
        Assert.Contains("joy.x", warning);
        Assert.Contains("Acelerador (j_throttle)", warning);
        Assert.Contains("Embreagem (j_clutch)", warning);

        // Atribuir o mesmo eixo novo a duas funções também gera um único aviso com as duas.
        ControlsEditPlan both = ctx.Plan(
            profile,
            [],
            axisEdits: [new AxisEdit("j_throttle", PhysicalToken.Axis("joy2", "sl1")), new AxisEdit("j_brake", PhysicalToken.Axis("joy2", "sl1"))]);
        string bothWarning = Assert.Single(both.Warnings);
        Assert.Contains("joy2.sl1", bothWarning);
        Assert.Contains("Acelerador (j_throttle)", bothWarning);
        Assert.Contains("Freio (j_brake)", bothWarning);
    }

    [Fact]
    public void AxisEdit_UnknownCompositeDuplicateOrWrongToken_ThrowsMappingValidation()
    {
        using var ctx = new Context();
        string dir = ctx.Fake.AddSteamProfile(MathuesHex, withControls: true);
        Ets2Profile profile = ctx.Profile(MathuesHex);

        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_inexistente", PhysicalToken.Axis("joy2", "rz"))]));
        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [], axisEdits: [new AxisEdit(" ", PhysicalToken.Axis("joy2", "rz"))]));
        Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_brake", PhysicalToken.Axis("joy2", "rz")), new AxisEdit("j_brake", null)]));

        MappingValidationException wrongToken = Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_brake", PhysicalToken.Button("joy2", 1))]));
        Assert.Contains("eixos analógicos", wrongToken.Message);

        MappingValidationException wrongForMix = Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [new BindingEdit("engine", PhysicalToken.Axis("joy2", "rz"))]));
        Assert.Contains("botões e POVs", wrongForMix.Message);

        string controlsPath = Path.Combine(dir, "controls.sii");
        string text = TextFile.ReadText(controlsPath).Replace("input j_brake `joy.z`", "input j_brake `joy.z | joy.x`");
        File.WriteAllText(controlsPath, text);
        MappingValidationException composite = Assert.Throws<MappingValidationException>(() =>
            ctx.Plan(profile, [], axisEdits: [new AxisEdit("j_brake", PhysicalToken.Axis("joy2", "rz"))]));
        Assert.Contains("composta", composite.Message);
    }
}
