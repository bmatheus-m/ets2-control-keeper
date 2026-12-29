using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class ControlsParserTests
{
    [Fact]
    public void Parse_RealFile_HasExpectedStructure()
    {
        ControlsDocument document = ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

        Assert.Equal(32, document.Version);
        Assert.Equal(600, document.DeclaredLineCount);
        Assert.Equal(600, document.Lines.Count);
        Assert.Equal(10, document.Lines.Count(l => l.Kind == "device"));
        Assert.Equal(6, document.Lines.Count(l => l.Kind == "input"));
        Assert.Equal(80, document.Lines.Count(l => l.Kind == "constant"));
        Assert.Equal(504, document.Lines.Count(l => l.Kind == "mix"));
        Assert.Equal("\r\n", document.NewLine);
        Assert.True(document.EndsWithNewLine);
    }

    [Fact]
    public void Parse_RealFile_ExtractsPxnDevicesAndGearBindings()
    {
        ControlsDocument document = ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

        Assert.Equal(2, document.Devices.Count);
        Assert.Equal("joy", document.Devices[0].Slot);
        Assert.Equal(DeviceFixtures.PedalsProduct, document.Devices[0].ProductGuid);
        Assert.Equal(DeviceFixtures.PedalsInstance, document.Devices[0].InstanceGuid);
        Assert.Equal("joy2", document.Devices[1].Slot);
        Assert.Equal(DeviceFixtures.WheelProduct, document.Devices[1].ProductGuid);
        Assert.Equal(DeviceFixtures.WheelInstance, document.Devices[1].InstanceGuid);

        Assert.Equal("joy2.x", document.GetInput("j_steer"));
        Assert.Equal("joy.y", document.GetInput("j_throttle"));
        Assert.Equal("joy.z", document.GetInput("j_brake"));
        Assert.Equal("joy.x", document.GetInput("j_clutch"));
        Assert.Equal(0.02, document.GetConstantAsDouble("c_steer_dz"));
        Assert.Equal(5.0, document.GetConstantAsDouble("c_ff_gain"));
        Assert.Equal("joy2.b23?0 | semantical.gear1?0", document.Find("mix", "gear1")!.Expression);
        Assert.Equal("joy2.b16?0 | semantical.gearsel1tgl?0", document.Find("mix", "gearsel1tgl")!.Expression);
    }

    [Fact]
    public void RenderUnchanged_RealFile_IsByteIdentical()
    {
        string original = TestPaths.ReadFixture("controls-v32-real.sii");
        ControlsDocument document = ControlsParser.Parse(original);

        Assert.Equal(original, document.RenderUnchanged());
    }

    [Fact]
    public void RenderWithReplacement_ChangesOnlyThatLineAndKeepsCrlf()
    {
        string original = TestPaths.ReadFixture("controls-v32-real.sii");
        ControlsDocument document = ControlsParser.Parse(original);

        string updated = document.RenderWithReplacements(new Dictionary<string, string>
        {
            ["mix:gear1"] = "mix gear1 `joy2.b24?0 | semantical.gear1?0`",
        });

        Assert.Contains(" config_lines[546]: \"mix gear1 `joy2.b24?0 | semantical.gear1?0`\"\r\n", updated);
        ControlsDocument reparsed = ControlsParser.Parse(updated);
        Assert.Equal("joy2.b24?0 | semantical.gear1?0", reparsed.Find("mix", "gear1")!.Expression);
        Assert.Equal("joy2.b17?0 | semantical.gear2?0", reparsed.Find("mix", "gear2")!.Expression);
        Assert.Equal(600, reparsed.Lines.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("não é sii")]
    [InlineData("SiiNunit\n{\ninput_config : x {\n version: 32\n config_lines: 2\n config_lines[0]: \"mix a `1`\"\n}\n}\n")]
    [InlineData("SiiNunit\n{\ninput_config : x {\n version: 32\n config_lines: 1\n config_lines[1]: \"mix a `1`\"\n}\n}\n")]
    [InlineData("SiiNunit\n{\ninput_config : x {\n config_lines: 1\n config_lines[0]: \"mix a `1`\"\n}\n}\n")]
    [InlineData("SiiNunit\n{\ninput_config : x {\n version: 32\n config_lines: 1\n config_lines[0]: \"mix a 1\"\n}\n}\n")]
    public void Parse_InvalidContent_ThrowsFormatException(string text)
    {
        Assert.Throws<ControlsFormatException>(() => ControlsParser.Parse(text));
    }
}
