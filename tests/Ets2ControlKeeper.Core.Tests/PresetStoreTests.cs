using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Presets;

namespace Ets2ControlKeeper.Core.Tests;

public class PresetStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_List_Load_Delete_Roundtrip()
    {
        using var temp = new TempFolder();
        var store = new PresetStore(temp.Combine("Presets"));
        string controls = TestPaths.ReadFixture("controls-v32-real.sii");
        var local = new Dictionary<string, string> { ["g_trans"] = "2", ["g_hshifter_layout"] = "range" };
        var driving = new Dictionary<string, string> { ["g_abs"] = "1" };
        var devices = new List<PresetDeviceInfo>
        {
            new() { Slot = "joy", InstanceGuid = DeviceFixtures.PedalsInstance, ProductGuid = DeviceFixtures.PedalsProduct, DisplayName = "PXN-A3?0" },
            new() { Slot = "joy2", InstanceGuid = DeviceFixtures.WheelInstance, ProductGuid = DeviceFixtures.WheelProduct, DisplayName = "PXN-V10 Wheel" },
        };

        ControlPreset first = store.Create("Meu PXN", controls, "Draghoul", FakeEts2Home.DragoulHex, "1.62.4.2", local, driving, devices, T0);
        ControlPreset second = store.Create("Meu PXN", controls, "Draghoul", FakeEts2Home.DragoulHex, "1.62.4.2", local, driving, devices, T0.AddMinutes(1));

        Assert.Equal("Meu PXN", first.Name);
        Assert.Equal("Meu PXN (2)", second.Name);
        Assert.Equal(32, first.ControlsVersion);
        Assert.Equal(600, first.ControlsLineCount);
        Assert.Equal(64, first.ControlsFileSha256.Length);
        Assert.NotEqual(first.Id, second.Id);
        Assert.True(File.Exists(Path.Combine(store.GetPresetDirectory(first.Id), "preset.json")));
        Assert.True(File.Exists(Path.Combine(store.GetPresetDirectory(first.Id), "controls.sii")));
        Assert.Equal(controls, store.LoadControlsText(first.Id));

        IReadOnlyList<ControlPreset> listed = store.List();
        Assert.Empty(store.LastErrors);
        Assert.Equal(2, listed.Count);
        Assert.Equal(second.Id, listed[0].Id);
        Assert.Equal(first.Id, listed[1].Id);
        ControlPreset loaded = listed.Single(p => p.Id == first.Id);
        Assert.Equal("Draghoul", loaded.SourceProfileName);
        Assert.Equal("1.62.4.2", loaded.GameVersion);
        Assert.Equal("2", loaded.LocalSettings["g_trans"]);
        Assert.Equal("1", loaded.DrivingSettings["g_abs"]);
        Assert.Equal("PXN-V10 Wheel", loaded.Devices[1].DisplayName);

        store.Delete(first.Id);
        Assert.False(Directory.Exists(store.GetPresetDirectory(first.Id)));
        Assert.Single(store.List());
    }

    [Fact]
    public void List_CorruptPreset_IsSkippedWithError()
    {
        using var temp = new TempFolder();
        var store = new PresetStore(temp.Combine("Presets"));
        string corruptId = "0123456789abcdef0123456789abcdef";
        Directory.CreateDirectory(Path.Combine(store.RootDirectory, corruptId));
        File.WriteAllText(Path.Combine(store.RootDirectory, corruptId, "preset.json"), "{ isso não é json");
        Directory.CreateDirectory(Path.Combine(store.RootDirectory, "pasta-solta"));

        IReadOnlyList<ControlPreset> listed = store.List();

        Assert.Empty(listed);
        Assert.Equal(2, store.LastErrors.Count);
    }

    [Fact]
    public void Create_InvalidInputs_Throw()
    {
        using var temp = new TempFolder();
        var store = new PresetStore(temp.Combine("Presets"));
        string controls = SampleControls.Create();

        Assert.Throws<PresetValidationException>(() => store.Create("   ", controls, "p", "p", "1", new Dictionary<string, string>(), new Dictionary<string, string>(), []));
        Assert.Throws<PresetValidationException>(() => store.Create(new string('a', 101), controls, "p", "p", "1", new Dictionary<string, string>(), new Dictionary<string, string>(), []));
        Assert.Throws<Ets2ControlKeeper.Core.Sii.ControlsFormatException>(() => store.Create("x", "invalido", "p", "p", "1", new Dictionary<string, string>(), new Dictionary<string, string>(), []));
        Assert.Throws<ArgumentException>(() => store.LoadControlsText("../../fora"));
        Assert.Throws<ArgumentException>(() => store.Delete("nao-e-id"));
    }
}
