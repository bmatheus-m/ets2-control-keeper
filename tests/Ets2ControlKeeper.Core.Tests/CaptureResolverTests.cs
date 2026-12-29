using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class CaptureResolverTests
{
    private static ControlsDocument Fixture() => ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

    [Fact]
    public void Resolve_SameInstanceAndProduct_ReturnsDeclaredSlot()
    {
        CaptureResolution wheel = CaptureResolver.Resolve(DeviceFixtures.Wheel(), Fixture().Devices);
        CaptureResolution pedals = CaptureResolver.Resolve(DeviceFixtures.Pedals(), Fixture().Devices);

        Assert.Equal(CaptureResolutionStatus.SameInstance, wheel.Status);
        Assert.Equal("joy2", wheel.Slot);
        Assert.True(wheel.IsResolved);
        Assert.Equal("joy", pedals.Slot);
        Assert.Null(CaptureResolver.DescribeFailure(DeviceFixtures.Wheel(), wheel));
    }

    [Fact]
    public void Resolve_MovedUsbPort_UsesProductGuidWhenUnique()
    {
        CaptureResolution moved = CaptureResolver.Resolve(
            DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance),
            Fixture().Devices);

        Assert.Equal(CaptureResolutionStatus.MovedInstance, moved.Status);
        Assert.Equal("joy2", moved.Slot);
        Assert.True(moved.IsResolved);
    }

    [Fact]
    public void Resolve_UnknownDevice_IsNotDeclared()
    {
        var unknown = new Ets2ControlKeeper.Core.Models.InputDeviceInfo(
            "{11111111-2222-3333-4444-555555555555}",
            "{999911FF-0000-0000-0000-504944564944}",
            "Controle genérico");

        CaptureResolution resolution = CaptureResolver.Resolve(unknown, Fixture().Devices);

        Assert.Equal(CaptureResolutionStatus.NotDeclared, resolution.Status);
        Assert.Null(resolution.Slot);
        Assert.False(resolution.IsResolved);
        string? message = CaptureResolver.DescribeFailure(unknown, resolution);
        Assert.Contains("Controle genérico", message);
        Assert.Contains("não está declarado", message);
    }

    [Fact]
    public void Resolve_TwoSlotsWithSameProduct_IsAmbiguousOnlyForMovedInstance()
    {
        // Dois slots com o mesmo par de volantes (mesmo ID de produto, instâncias diferentes).
        string joyLine = "device joy `di8.'{374D1EA0-0398-11F2-8001-444553540000}|{A30111FF-0000-0000-0000-504944564944}'`";
        string secondWheel = "device joy3 `di8.'{C6BFD9D0-0398-11F2-8006-444553540000}|{324511FF-0000-0000-0000-504944564944}'`";
        ControlsDocument document = ControlsParser.Parse(
            SampleControls.Create().Replace(joyLine, secondWheel));

        Assert.Equal(2, document.Devices.Count);

        // Instância exata continua resolvendo sem ambiguidade.
        CaptureResolution exact = CaptureResolver.Resolve(DeviceFixtures.Wheel(), document.Devices);
        Assert.Equal(CaptureResolutionStatus.SameInstance, exact.Status);
        Assert.Equal("joy2", exact.Slot);

        // Instância desconhecida (mudou de porta) com dois candidatos é ambígua.
        CaptureResolution moved = CaptureResolver.Resolve(DeviceFixtures.Wheel(DeviceFixtures.WheelMovedInstance), document.Devices);
        Assert.Equal(CaptureResolutionStatus.Ambiguous, moved.Status);
        Assert.Null(moved.Slot);
        Assert.Equal(2, moved.CandidateCount);
        Assert.Contains("mesmo ID de produto", CaptureResolver.DescribeFailure(DeviceFixtures.Wheel(), moved));
    }

    [Fact]
    public void Resolve_EmptyDeclaredList_IsNotDeclared()
    {
        CaptureResolution resolution = CaptureResolver.Resolve(DeviceFixtures.Wheel(), Array.Empty<ControlsDevice>());

        Assert.Equal(CaptureResolutionStatus.NotDeclared, resolution.Status);
    }
}
