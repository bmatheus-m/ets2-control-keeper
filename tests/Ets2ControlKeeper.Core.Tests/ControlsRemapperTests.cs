using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class ControlsRemapperTests
{
    private static ControlsDocument RealDocument() =>
        ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

    [Fact]
    public void Remap_SameDevices_DoesNotChangeText()
    {
        ControlsDocument document = RealDocument();

        ControlsRemapResult result = ControlsRemapper.Remap(document, DeviceFixtures.Both());

        Assert.Equal(document.OriginalText, result.Text);
        Assert.All(result.Devices, d => Assert.Equal(RemapStatus.Same, d.Status));
        Assert.Equal(2, result.Devices.Count);
        Assert.Equal("PXN-A3?0", result.Devices[0].DisplayName);
        Assert.Equal("PXN-V10 Wheel", result.Devices[1].DisplayName);
    }

    [Fact]
    public void Remap_OnlyWheelMoved_UpdatesWheelInstanceGuidAndKeepsPedals()
    {
        ControlsDocument document = RealDocument();

        ControlsRemapResult result = ControlsRemapper.Remap(document, [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Pedals()]);

        DeviceRemapStatus pedals = result.Devices.Single(d => d.Slot == "joy");
        DeviceRemapStatus wheel = result.Devices.Single(d => d.Slot == "joy2");
        Assert.Equal(RemapStatus.Same, pedals.Status);
        Assert.Equal(RemapStatus.Updated, wheel.Status);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, wheel.EffectiveInstanceGuid);
        Assert.Equal(DeviceFixtures.WheelProduct, wheel.ProductGuid);

        ControlsDocument remapped = ControlsParser.Parse(result.Text);
        Assert.Equal(DeviceFixtures.PedalsInstance, remapped.Devices[0].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, remapped.Devices[1].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelProduct, remapped.Devices[1].ProductGuid);
        Assert.Equal(DeviceFixtures.PedalsInstance, remapped.Devices[0].InstanceGuid);
        Assert.Equal("joy2.x", remapped.GetInput("j_steer"));
        Assert.Equal("joy2.b23?0 | semantical.gear1?0", remapped.Find("mix", "gear1")!.Expression);
        Assert.Equal(remapped.OriginalText, result.Text);
    }

    [Fact]
    public void Remap_BothDevicesMoved_UpdatesBoth()
    {
        ControlsDocument document = RealDocument();

        ControlsRemapResult result = ControlsRemapper.Remap(
            document,
            [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Pedals(DeviceFixtures.PedalsMovedInstance)]);

        Assert.All(result.Devices, d => Assert.Equal(RemapStatus.Updated, d.Status));
        ControlsDocument remapped = ControlsParser.Parse(result.Text);
        Assert.Equal(DeviceFixtures.PedalsMovedInstance, remapped.Devices[0].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, remapped.Devices[1].InstanceGuid);
    }

    [Fact]
    public void Remap_DeviceAbsent_KeepsGuidAndReportsNotFound()
    {
        ControlsDocument document = RealDocument();

        ControlsRemapResult result = ControlsRemapper.Remap(document, [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance)]);

        DeviceRemapStatus pedals = result.Devices.Single(d => d.Slot == "joy");
        DeviceRemapStatus wheel = result.Devices.Single(d => d.Slot == "joy2");
        Assert.Equal(RemapStatus.NotFound, pedals.Status);
        Assert.Equal(DeviceFixtures.PedalsInstance, pedals.EffectiveInstanceGuid);
        Assert.Equal(RemapStatus.Updated, wheel.Status);

        ControlsDocument remapped = ControlsParser.Parse(result.Text);
        Assert.Equal(DeviceFixtures.PedalsInstance, remapped.Devices[0].InstanceGuid);
        Assert.Equal(DeviceFixtures.WheelMovedInstance, remapped.Devices[1].InstanceGuid);
    }

    [Fact]
    public void Remap_AmbiguousProduct_DoesNotGuess()
    {
        ControlsDocument document = RealDocument();
        string secondInstance = "{C6BFD9D0-0398-11F2-8005-444553540000}";

        ControlsRemapResult result = ControlsRemapper.Remap(
            document,
            [DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), DeviceFixtures.Wheel(secondInstance), DeviceFixtures.Pedals()]);

        DeviceRemapStatus wheel = result.Devices.Single(d => d.Slot == "joy2");
        Assert.Equal(RemapStatus.Ambiguous, wheel.Status);
        Assert.Equal(2, wheel.CandidateCount);
        Assert.Equal(DeviceFixtures.WheelInstance, wheel.EffectiveInstanceGuid);
        Assert.Equal(document.OriginalText, result.Text);
    }

    [Fact]
    public void Remap_UsesPresetDisplayNameEvenWhenDisconnected()
    {
        ControlsDocument document = RealDocument();
        var presetDevices = new List<PresetDeviceInfo>
        {
            new() { Slot = "joy", ProductGuid = DeviceFixtures.PedalsProduct, DisplayName = "PXN-A3?0" },
            new() { Slot = "joy2", ProductGuid = DeviceFixtures.WheelProduct, DisplayName = "PXN-V10 Wheel" },
        };

        ControlsRemapResult result = ControlsRemapper.Remap(document, [], presetDevices);

        Assert.Equal("PXN-A3?0", result.Devices[0].DisplayName);
        Assert.Equal("PXN-V10 Wheel", result.Devices[1].DisplayName);
        Assert.All(result.Devices, d => Assert.Equal(RemapStatus.NotFound, d.Status));
    }
}

public class DeviceIdFormatterTests
{
    [Fact]
    public void FormatVidPid_DecodesPxnProducts()
    {
        Assert.Equal("VID 11FF · PID A301", DeviceIdFormatter.FormatVidPid(DeviceFixtures.PedalsProduct));
        Assert.Equal("VID 11FF · PID 3245", DeviceIdFormatter.FormatVidPid(DeviceFixtures.WheelProduct));
    }

    [Fact]
    public void NormalizeGuid_UppercasesAndAddsBraces()
    {
        Assert.Equal(
            "{A6BFD9D0-0398-11F2-8002-444553540000}",
            DeviceIdFormatter.NormalizeGuid("a6bfd9d0-0398-11f2-8002-444553540000"));
    }
}
