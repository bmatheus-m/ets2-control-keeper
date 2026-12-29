using Ets2ControlKeeper.Core.Config;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.Core.Tests;

public class ConfigFileTests
{
    [Fact]
    public void ExtractKeys_RealConfigLocal_GetsControlKeysInCanonicalOrder()
    {
        string real = TestPaths.ReadFixture("config_local-real.cfg");

        Dictionary<string, string> keys = ConfigFile.ExtractKeys(real, ConfigKeys.LocalControlKeys);

        Assert.Equal(11, keys.Count);
        Assert.Equal("2", keys["g_trans"]);
        Assert.Equal("range", keys["g_hshifter_layout"]);
        Assert.Equal("3", keys["g_hshifter_split"]);
        Assert.Equal("1", keys["g_hshifter_layout_shifting"]);
        Assert.Equal("1", keys["g_hshifter_synchronized"]);
        Assert.Equal("900", keys["g_steer_anim_range"]);
        Assert.Equal("1", keys["g_steer_autocenter"]);
        Assert.Equal("1.0", keys["g_pedal_clutch_range"]);
        Assert.Equal("1.0", keys["g_brake_intensity"]);
        Assert.Equal("0.0", keys["g_clutch_brake"]);
        Assert.Equal("1", keys["g_input_configured"]);
        Assert.Equal(ConfigKeys.LocalControlKeys, keys.Keys.ToArray());
    }

    [Fact]
    public void ExtractKeys_RealGlobalConfig_GetsDrivingAids()
    {
        string real = TestPaths.ReadFixture("config-global-real.cfg");

        Dictionary<string, string> keys = ConfigFile.ExtractKeys(real, ConfigKeys.DrivingAidKeys);

        Assert.Equal(8, keys.Count);
        Assert.Equal("1", keys["g_anti_slip"]);
        Assert.Equal("1", keys["g_abs"]);
        Assert.Equal("0", keys["g_intelligent_transmission"]);
        Assert.Equal("1", keys["g_auto_traffic_headlights"]);
    }

    [Fact]
    public void Overlay_ReplacesOnlySpecifiedKeysAndPreservesRest()
    {
        string original =
            "# comentário\r\n" +
            "\r\n" +
            "uset s_master_volume \"0.75\"\r\n" +
            "uset g_trans \"1\"\r\n" +
            "uset g_hshifter_layout \"split\"\r\n" +
            "uset g_input_configured \"0\"\r\n" +
            "uset custom_unknown \"abc\"\r\n";

        ConfigOverlayResult result = ConfigFile.Overlay(
            original,
            new Dictionary<string, string>
            {
                ["g_trans"] = "2",
                ["g_hshifter_layout"] = "range",
                ["g_input_configured"] = "0",
            },
            "config_local.cfg");

        Assert.True(result.HasFileChanges);
        Assert.Equal(2, result.ChangedCount);
        Assert.Equal(0, result.AddedCount);
        Assert.Equal(1, result.EqualCount);
        Assert.Contains("# comentário\r\n\r\n", result.Text);
        Assert.Contains("uset s_master_volume \"0.75\"\r\n", result.Text);
        Assert.Contains("uset g_trans \"2\"\r\n", result.Text);
        Assert.Contains("uset g_hshifter_layout \"range\"\r\n", result.Text);
        Assert.Contains("uset custom_unknown \"abc\"\r\n", result.Text);
        Assert.DoesNotContain("uset g_trans \"1\"", result.Text);
        Assert.DoesNotContain("\n", result.Text.Replace("\r\n", string.Empty));

        KeyChange trans = result.Changes.Single(c => c.Key == "g_trans");
        Assert.True(trans.Changed);
        Assert.Equal("1", trans.OldValue);
        Assert.Equal("2", trans.NewValue);
        Assert.Equal("Tipo de câmbio", trans.Label);
        Assert.False(result.Changes.Single(c => c.Key == "g_input_configured").Changed);
    }

    [Fact]
    public void Overlay_UnchangedValues_ReturnsOriginalExactly()
    {
        string original = "# header\r\nuset g_trans \"2\"\r\nuset g_hshifter_layout \"range\"\r\n";
        ConfigOverlayResult result = ConfigFile.Overlay(
            original,
            new Dictionary<string, string> { ["g_trans"] = "2", ["g_hshifter_layout"] = "range" },
            "config_local.cfg");

        Assert.False(result.HasFileChanges);
        Assert.Equal(original, result.Text);
        Assert.All(result.Changes, c => Assert.False(c.Changed));
    }

    [Fact]
    public void Overlay_AppendsMissingKeysAtEnd()
    {
        string original = "# header\r\nuset s_master_volume \"0.75\"\r\n";

        ConfigOverlayResult result = ConfigFile.Overlay(
            original,
            new Dictionary<string, string> { ["g_trans"] = "2", ["g_hshifter_layout"] = "range" },
            "config_local.cfg");

        Assert.True(result.HasFileChanges);
        Assert.Equal(2, result.AddedCount);
        Assert.Contains("uset s_master_volume \"0.75\"\r\n", result.Text);
        Assert.EndsWith("uset g_trans \"2\"\r\nuset g_hshifter_layout \"range\"\r\n", result.Text);
        Assert.All(result.Changes, c => Assert.Null(c.OldValue));
    }

    [Fact]
    public void Overlay_CreatesNewConfigFileWhenTargetMissing()
    {
        ConfigOverlayResult result = ConfigFile.Overlay(
            null,
            new Dictionary<string, string> { ["g_trans"] = "2", ["g_input_configured"] = "1" },
            "config_local.cfg");

        Assert.True(result.HasFileChanges);
        Assert.Equal("# prism3d variable config data\r\n\r\nuset g_trans \"2\"\r\nuset g_input_configured \"1\"\r\n", result.Text);
        Assert.Equal(2, result.AddedCount);
    }

    [Fact]
    public void Overlay_UpdatesDuplicateLinesAndHandlesPlainValues()
    {
        string original = "uset g_trans 1\nuset g_trans \"0\"\nconst x \"y\"\n";

        ConfigOverlayResult result = ConfigFile.Overlay(
            original,
            new Dictionary<string, string> { ["g_trans"] = "2" },
            "config_local.cfg");

        Assert.Equal("uset g_trans \"2\"\nuset g_trans \"2\"\nconst x \"y\"\n", result.Text);
        Assert.Equal(1, result.ChangedCount);
    }

    [Fact]
    public void Overlay_RejectsQuoteOrNewLineInValues()
    {
        var malicious = new Dictionary<string, string> { ["g_trans"] = "2\"\r\nuset g_abs \"0" };
        Assert.Throws<PresetValidationException>(() => ConfigFile.Overlay("uset g_trans \"1\"\r\n", malicious, "config_local.cfg"));
    }

    [Fact]
    public void FormatDisplayValue_DecodesTransmissionAndLayout()
    {
        Assert.Equal("2 — Câmbio H", ConfigKeys.FormatDisplayValue("g_trans", "2"));
        Assert.Equal("range — Range", ConfigKeys.FormatDisplayValue("g_hshifter_layout", "range"));
        Assert.Equal("1.0", ConfigKeys.FormatDisplayValue("g_brake_intensity", "1.0"));
        Assert.Equal("(ausente)", ConfigKeys.FormatDisplayValue("g_trans", null));
    }
}
