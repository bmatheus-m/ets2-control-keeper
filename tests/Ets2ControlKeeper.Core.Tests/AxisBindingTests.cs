using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class AxisBindingTests
{
    [Theory]
    [InlineData("joy2.x", "joy2", "x")]
    [InlineData("joy.y", "joy", "y")]
    [InlineData("joy2.rx", "joy2", "rx")]
    [InlineData("joy2.rz", "joy2", "rz")]
    [InlineData("JOY2.SL1", "joy2", "sl1")]
    [InlineData("joy.sl2", "joy", "sl2")]
    [InlineData("  joy2.ry  ", "joy2", "ry")]
    public void TryParseToken_AcceptsSingleCanonicalAxis(string expression, string slot, string code)
    {
        Assert.True(AxisBinding.TryParseToken(expression, out PhysicalToken? token));
        Assert.NotNull(token);
        Assert.Equal(PhysicalTokenKind.Axis, token!.Kind);
        Assert.Equal(slot, token.Slot);
        Assert.Equal(code, token.Code);
        Assert.True(AxisBinding.IsEditable(expression));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TryParseToken_EmptyExpression_IsEditableWithoutToken(string expression)
    {
        Assert.True(AxisBinding.TryParseToken(expression, out PhysicalToken? token));
        Assert.Null(token);
        Assert.Equal(string.Empty, AxisBinding.SetToken(expression, null));
    }

    [Theory]
    [InlineData("joy2.x?0")]
    [InlineData("joy2.b17")]
    [InlineData("joy2.x2")]
    [InlineData("mouse.x")]
    [InlineData("joy2.x | joy.y")]
    [InlineData("joy2.x + joy.y")]
    [InlineData("steer")]
    [InlineData("joy2.")]
    public void TryParseToken_RejectsNonEditableExpressions(string expression)
    {
        Assert.False(AxisBinding.TryParseToken(expression, out PhysicalToken? token));
        Assert.Null(token);
        Assert.False(AxisBinding.IsEditable(expression));
    }

    [Fact]
    public void SetToken_ReplacesOrClearsAxis()
    {
        PhysicalToken rx = PhysicalToken.Axis("joy2", "rx");

        Assert.Equal("joy2.rx", AxisBinding.SetToken("joy2.x", rx));
        Assert.Equal("joy.y", AxisBinding.SetToken("joy2.rx", PhysicalToken.Axis("joy", "y")));
        Assert.Equal(string.Empty, AxisBinding.SetToken("joy2.x", null));
        Assert.Equal("joy2.rx", AxisBinding.SetToken(string.Empty, rx));
    }

    [Fact]
    public void SetToken_RejectsButtonsAndCompositeInputLines()
    {
        Assert.Throws<MappingValidationException>(() =>
            AxisBinding.SetToken("joy2.x", PhysicalToken.Button("joy2", 1)));
        Assert.Throws<MappingValidationException>(() =>
            AxisBinding.SetToken("joy2.x | joy.y", PhysicalToken.Axis("joy2", "y")));
        Assert.Throws<MappingValidationException>(() =>
            AxisBinding.SetToken("keyboard.w?0", null));
    }

    [Fact]
    public void Catalog_RealFixture_ResolvesFourDrivingAxesAndExcludesCameraAxes()
    {
        ControlsDocument document = ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

        IReadOnlyList<MappingAxisBinding> axes = MappingAxisCatalog.Resolve(document);

        Assert.Equal(["j_steer", "j_throttle", "j_brake", "j_clutch"], axes.Select(a => a.Name).ToArray());
        Assert.Equal(["Volante", "Acelerador", "Freio", "Embreagem"], axes.Select(a => a.Label).ToArray());
        Assert.All(axes, a => Assert.True(a.IsEditable));
        Assert.All(axes, a => Assert.True(a.Definition.Featured));
        Assert.All(axes, a => Assert.Equal(MappingCategories.Axes, a.Category));
        Assert.Equal("joy2.x", axes[0].Token!.Binding);
        Assert.Equal("joy.y", axes[1].Token!.Binding);
        Assert.Equal("joy.z", axes[2].Token!.Binding);
        Assert.Equal("joy.x", axes[3].Token!.Binding);
        Assert.Equal("joy2.x", axes[0].Expression);

        Assert.DoesNotContain(axes, a => a.Name is "j_look_ud" or "j_look_lr");
        Assert.Null(MappingAxisCatalog.Find("j_look_ud"));
        Assert.Equal("Freio (j_brake)", MappingAxisCatalog.DisplayName("j_brake"));
        Assert.Equal("j_desconhecido", MappingAxisCatalog.DisplayName("j_desconhecido"));
    }

    [Fact]
    public void Catalog_OnlyIncludesInputLinesPresentInProfile()
    {
        ControlsDocument sample = ControlsParser.Parse(SampleControls.Create());

        IReadOnlyList<MappingAxisBinding> axes = MappingAxisCatalog.Resolve(sample);

        Assert.Equal(["j_steer", "j_throttle"], axes.Select(a => a.Name).ToArray());
        Assert.Equal("joy2.x", axes[0].Token!.Binding);
        Assert.Equal("joy.y", axes[1].Token!.Binding);
    }

    [Fact]
    public void Catalog_EmptyInputIsEditable_CompositeInputIsNot()
    {
        string text = SampleControls.Create()
            .Replace("input j_throttle `joy.y`", "input j_throttle ``");
        ControlsDocument document = ControlsParser.Parse(text);

        MappingAxisBinding throttle = MappingAxisCatalog.Resolve(document).Single(a => a.Name == "j_throttle");
        Assert.True(throttle.IsEditable);
        Assert.Null(throttle.Token);
        Assert.Equal(string.Empty, throttle.Expression);

        string compositeText = SampleControls.Create()
            .Replace("input j_throttle `joy.y`", "input j_throttle `joy.y | joy.z`");
        Assert.NotEqual(SampleControls.Create(), compositeText);
        MappingAxisBinding binding = MappingAxisCatalog.Resolve(ControlsParser.Parse(compositeText)).Single(a => a.Name == "j_throttle");
        Assert.False(binding.IsEditable);
        Assert.Null(binding.Token);
        Assert.NotNull(binding.Reason);
    }
}

public class MappingFeaturedTests
{
    private static readonly string[] Expected =
    [
        "engine",
        "parkingbrake",
        "motorbrake",
        "gearup",
        "geardown",
        "gearsel1tgl",
        "lblinker",
        "rblinker",
        "flasher4way",
        "light",
        "hblight",
        "lighthorn",
        "horn",
        "wipers",
        "cruiectrl",
        "camcycle",
        "lookleft",
        "lookright",
        "showmirrors",
        "navmap",
    ];

    [Fact]
    public void FeaturedActions_AreExactlyTheApprovedList()
    {
        string[] featured = MappingCatalog.All.Where(d => d.Featured).Select(d => d.Name).OrderBy(n => n).ToArray();

        Assert.Equal(Expected.OrderBy(n => n).ToArray(), featured);
    }

    [Fact]
    public void FeaturedActions_RealFixture_AllPresentAndEditable()
    {
        ControlsDocument document = ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));
        List<MappingActionBinding> bindings = MappingCatalog.Resolve(document).ToList();
        List<MappingActionBinding> featured = bindings.Where(b => b.Definition.Featured).ToList();

        Assert.Equal(Expected.Length, featured.Count);
        Assert.All(featured, b => Assert.True(b.Analysis.IsEditable));
        Assert.Contains(featured, b => b.Name == "parkingbrake" && b.Label == "Freio de estacionamento");
        Assert.Contains(featured, b => b.Name == "light" && b.Label == "Faróis (ciclar)");
        Assert.Contains(featured, b => b.Name == "engine" && b.Label == "Ligar/desligar motor");

        // Ações fora da lista de destaque continuam no catálogo, mas não são "Principais".
        foreach (string name in new[] { "airhorn", "retarderup", "embrake", "gear1", "trailerbrake", "beacon", "diflock", "attach", "pause", "radio" })
        {
            MappingActionBinding binding = Assert.Single(bindings, b => b.Name == name);
            Assert.False(binding.Definition.Featured);
        }
    }

    [Fact]
    public void AxesCategory_IsFirstInOrder()
    {
        Assert.Equal(MappingCategories.Axes, MappingCategories.Order[0]);
        Assert.Equal("Volante e pedais", MappingCategories.Axes);
    }
}

public class AxisConflictsTests
{
    private static ControlsDocument Fixture() => ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

    [Fact]
    public void RealFixture_HasNoDuplicateAxisAssignments()
    {
        ControlsDocument document = Fixture();

        Assert.Empty(AxisConflicts.Find(document, "j_throttle", PhysicalToken.Axis("joy", "y")));
        Assert.Empty(AxisConflicts.Find(document, "j_steer", PhysicalToken.Axis("joy2", "x")));
        Assert.Empty(AxisConflicts.Find(document, "j_clutch", PhysicalToken.Axis("joy", "x")));
    }

    [Fact]
    public void Find_ReportsOtherInputFunctionUsingSameAxis()
    {
        ControlsDocument document = Fixture();
        PhysicalToken z = PhysicalToken.Axis("joy", "z");

        // Sem edições: só j_brake usa joy.z.
        Assert.Empty(AxisConflicts.Find(document, "j_brake", z));

        var pending = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["j_throttle"] = "joy.z",
        };

        BindingConflict conflict = Assert.Single(AxisConflicts.Find(document, "j_brake", z, pending));
        Assert.Equal("j_throttle", conflict.ActionName);
        Assert.Equal("Acelerador", conflict.Label);
        Assert.Equal("Acelerador (j_throttle)", conflict.DisplayName);
        Assert.Equal("Acelerador", conflict.ShortLabel);
        Assert.Equal("joy.z", conflict.Expression);
        Assert.True(conflict.Editable);

        // Limpar o acelerador resolve o conflito na hora.
        pending["j_throttle"] = string.Empty;
        Assert.Empty(AxisConflicts.Find(document, "j_brake", z, pending));
    }

    [Fact]
    public void Find_DuplicateInDocument_ReportsConflict()
    {
        ControlsDocument document = ControlsParser.Parse(
            SampleControls.Create().Replace("input j_throttle `joy.y`", "input j_throttle `joy2.x`"));
        PhysicalToken x = PhysicalToken.Axis("joy2", "x");

        BindingConflict conflict = Assert.Single(AxisConflicts.Find(document, "j_steer", x));
        Assert.Equal("j_throttle", conflict.ActionName);
        Assert.Equal("Acelerador (j_throttle)", conflict.DisplayName);
        Assert.Equal("joy2.x", conflict.Expression);
    }

    [Fact]
    public void Find_ButtonTokenOrUnknownFunction_ReturnsEmpty()
    {
        ControlsDocument document = Fixture();

        Assert.Empty(AxisConflicts.Find(document, "engine", PhysicalToken.Button("joy2", 1)));
        Assert.Empty(AxisConflicts.Find(document, "j_unknown", PhysicalToken.Axis("joy2", "rz")));
    }
}

public class AxisMotionDetectorTests
{
    private static int[] Rest() => [32767, 32767, 32767, 32767, 32767, 32767, 32767, 32767];

    [Fact]
    public void NoMovement_ReturnsNull()
    {
        int[] rest = Rest();
        Assert.Null(AxisMotionDetector.Detect(rest, (int[])rest.Clone()));
    }

    [Fact]
    public void BelowThreshold_ReturnsNull_AtThreshold_Detects()
    {
        int[] rest = Rest();
        int[] below = (int[])rest.Clone();
        below[1] = rest[1] + AxisMotionDetector.DefaultThreshold - 1;
        Assert.Null(AxisMotionDetector.Detect(rest, below));

        int[] at = (int[])rest.Clone();
        at[1] = rest[1] + AxisMotionDetector.DefaultThreshold;
        AxisMovement movement = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect(rest, at));
        Assert.Equal(1, movement.Index);
        Assert.Equal("y", movement.Code);
        Assert.Equal(AxisMotionDetector.DefaultThreshold, movement.Delta);
    }

    [Fact]
    public void AxisPressedFromRest_AndWheelTurnedNegative_AreDetected()
    {
        int[] rest = [0, 0, 0, 0, 0, 0, 0, 0];
        int[] pressed = [0, 0, 0, 65535, 0, 0, 0, 0];
        AxisMovement rx = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect(rest, pressed));
        Assert.Equal(3, rx.Index);
        Assert.Equal("rx", rx.Code);

        int[] wheelRest = Rest();
        int[] wheelLeft = (int[])wheelRest.Clone();
        wheelLeft[0] = 1000;
        AxisMovement x = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect(wheelRest, wheelLeft));
        Assert.Equal(0, x.Index);
        Assert.Equal("x", x.Code);
        Assert.Equal(31767, x.Delta);
    }

    [Fact]
    public void LargestDeltaWins_WhenSeveralAxesMove()
    {
        int[] rest = [0, 0, 0, 0, 0, 0, 0, 0];
        int[] current = [9000, 60000, 0, 0, 0, 0, 0, 0];
        AxisMovement movement = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect(rest, current));
        Assert.Equal(1, movement.Index);
        Assert.Equal("y", movement.Code);

        AxisMovement second = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect(rest, current, threshold: 8500));
        Assert.Equal(1, second.Index);
        Assert.Equal(60000, second.Delta);
    }

    [Fact]
    public void AxisCodeMapping_CoversAllEightDirectInputAxes()
    {
        Assert.Equal(["x", "y", "z", "rx", "ry", "rz", "sl1", "sl2"], AxisCodes.All.ToArray());
        for (int i = 0; i < AxisCodes.Count; i++)
        {
            int[] rest = new int[AxisCodes.Count];
            int[] current = new int[AxisCodes.Count];
            current[i] = 10000;
            AxisMovement movement = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect(rest, current));
            Assert.Equal(i, movement.Index);
            Assert.Equal(AxisCodes.All[i], movement.Code);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => AxisCodes.ToEtsCode(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AxisCodes.ToEtsCode(8));
    }

    [Fact]
    public void ShortArraysAndInvalidThreshold_AreHandled()
    {
        Assert.Null(AxisMotionDetector.Detect([], []));
        Assert.Null(AxisMotionDetector.Detect([0, 0, 0], [0, 5000, 0]));
        AxisMovement movement = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect([0, 0, 0], [0, 10000, 0, 65535]));
        Assert.Equal("y", movement.Code);
        Assert.Equal(10000, movement.Delta);
        AxisMovement clipped = Assert.IsType<AxisMovement>(AxisMotionDetector.Detect([0, 0, 0, 0], [0, 10000, 0]));
        Assert.Equal("y", clipped.Code);
        Assert.Throws<ArgumentOutOfRangeException>(() => AxisMotionDetector.Detect([0], [10000], threshold: 0));
    }
}
