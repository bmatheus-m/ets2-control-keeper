using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class BindingExpressionTests
{
    [Fact]
    public void PhysicalToken_FactoriesAndParsing_RoundTrip()
    {
        PhysicalToken button = PhysicalToken.Button("JOY2", 17);
        Assert.Equal("joy2.b17", button.Binding);
        Assert.Equal("joy2.b17?0", button.ExpressionTerm);
        Assert.Equal("Botão 17", button.DisplayLabel);
        Assert.Equal("Botão 17 (joy2.b17)", button.DisplayWithSlot);
        Assert.True(button.IsBindable);

        PhysicalToken pov = PhysicalToken.PointOfView("joy2", 1, "LEFT");
        Assert.Equal("joy2.pov1_left", pov.Binding);
        Assert.Equal("joy2.pov1_left?0", pov.ExpressionTerm);
        Assert.Equal("POV 1 ←", pov.DisplayLabel);
        Assert.True(pov.IsBindable);

        PhysicalToken axis = PhysicalToken.Axis("joy", "X");
        Assert.Equal("joy.x", axis.Binding);
        Assert.Equal("joy.x", axis.ExpressionTerm);
        Assert.Equal("Eixo X", axis.DisplayLabel);
        Assert.False(axis.IsBindable);

        Assert.True(PhysicalToken.TryParse("joy2.b17", out PhysicalToken? parsed));
        Assert.Equal(button, parsed);
        Assert.True(PhysicalToken.TryParse("joy2.b17?0", out parsed));
        Assert.Equal(button, parsed);
        Assert.True(PhysicalToken.TryParse(" joy2.pov1_left?0 ", out parsed));
        Assert.Equal(pov, parsed);
        Assert.True(PhysicalToken.TryParse("joy.x", out parsed));
        Assert.Equal(axis, parsed);
        Assert.True(PhysicalToken.TryParse("joy2.rx", out parsed));
        Assert.Equal("joy2.rx", parsed!.Binding);
        Assert.True(PhysicalToken.TryParse("joy2.sl1", out parsed));
        Assert.Equal("joy2.sl1", parsed!.Binding);
    }

    [Theory]
    [InlineData("")]
    [InlineData("keyboard.e?0")]
    [InlineData("joy2.b0?0")]
    [InlineData("joy2.b129?0")]
    [InlineData("joy2.pov5_up?0")]
    [InlineData("joy2.pov1_diag?0")]
    [InlineData("joy2.banana?0")]
    [InlineData("joystick.b1?0")]
    [InlineData("joy2..b1?0")]
    public void PhysicalToken_TryParse_RejectsInvalid(string text)
    {
        Assert.False(PhysicalToken.TryParse(text, out PhysicalToken? token));
        Assert.Null(token);
    }

    [Theory]
    [InlineData(0, "up")]
    [InlineData(9000, "right")]
    [InlineData(18000, "down")]
    [InlineData(27000, "left")]
    [InlineData(-1, null)]
    [InlineData(4500, null)]
    [InlineData(13500, null)]
    [InlineData(22500, null)]
    [InlineData(31500, null)]
    public void PovDirection_MapsCardinalsAndIgnoresDiagonals(int degrees, string? expected)
    {
        Assert.Equal(expected, PhysicalToken.PovDirectionFromDegrees(degrees));
    }

    [Theory]
    [InlineData(4500, true)]
    [InlineData(13500, true)]
    [InlineData(22500, true)]
    [InlineData(31500, true)]
    [InlineData(0, false)]
    [InlineData(9000, false)]
    [InlineData(18000, false)]
    [InlineData(27000, false)]
    [InlineData(-1, false)]
    public void PovDiagonal_IsDetected(int degrees, bool expected)
    {
        Assert.Equal(expected, PhysicalToken.IsPovDiagonal(degrees));
    }

    [Fact]
    public void Analyze_EmptyAndSimpleExpressions_AreEditable()
    {
        BindingExpressionInfo empty = BindingExpression.Analyze("");
        Assert.True(empty.IsEditable);
        Assert.Empty(empty.Terms);
        Assert.Empty(empty.PhysicalTokens);

        BindingExpressionInfo engine = BindingExpression.Analyze("keyboard.e?0 | semantical.engine?0");
        Assert.True(engine.IsEditable);
        Assert.Equal(2, engine.Terms.Count);
        Assert.Empty(engine.PhysicalTokens);
        Assert.Equal("keyboard", engine.Terms[0].LogicalNamespace);
        Assert.Equal("e", engine.Terms[0].LogicalName);
        Assert.Equal("semantical", engine.Terms[1].LogicalNamespace);
        Assert.Equal("engine", engine.Terms[1].LogicalName);

        BindingExpressionInfo gearSel = BindingExpression.Analyze("joy2.b16?0 | semantical.gearsel1tgl?0");
        Assert.True(gearSel.IsEditable);
        PhysicalToken token = Assert.Single(gearSel.PhysicalTokens);
        Assert.Equal("joy2.b16", token.Binding);
        Assert.Equal(token, Assert.Single(gearSel.BindableTokens));
        Assert.True(gearSel.Terms[0].IsPhysical);
        Assert.False(gearSel.Terms[1].IsPhysical);

        BindingExpressionInfo many = BindingExpression.Analyze(
            "keyboard.enter?0 | keyboard.numenter?0 | ui_joy.selectfcs?0 | semantical.selectfcs?0");
        Assert.True(many.IsEditable);
        Assert.Equal(4, many.Terms.Count);

        BindingExpressionInfo mouse = BindingExpression.Analyze("mouse.wheel_up?0 | semantical.mapzoom_in?0");
        Assert.True(mouse.IsEditable);
    }

    [Theory]
    [InlineData("steering", "memory(j_steer_c?1, normalize(j_steer?0))")]
    [InlineData("looklranaraw", "memory(j_look_lr_c?1, deadzone(-sel(c_jilooklr, -j_look_lr?0, j_look_lr?0), c_lr_dz))")]
    [InlineData("sndedittool", "keyboard.lshift?0 & keyboard.rshift?0")]
    [InlineData("j_look_lr_c", "1")]
    [InlineData("camlr", "-mouse.rel_position.x?0 * c_msens - semantical.camlr?0")]
    [InlineData("dsteering", "dsteerleft - dsteerright")]
    [InlineData("complete", "modifier(no_modifier, keyboard.tab?0)")]
    public void Analyze_ComplexExpressions_AreNotEditable(string _, string expression)
    {
        BindingExpressionInfo info = BindingExpression.Analyze(expression);

        Assert.False(info.IsEditable);
        Assert.False(string.IsNullOrWhiteSpace(info.Reason));
    }

    [Fact]
    public void SetPhysicalToken_AddsTokenAtFront_AndPreservesLogicalTerms()
    {
        PhysicalToken b17 = PhysicalToken.Button("joy2", 17);

        string added = BindingExpression.SetPhysicalToken("keyboard.e?0 | semantical.engine?0", b17);
        Assert.Equal("joy2.b17?0 | keyboard.e?0 | semantical.engine?0", added);

        string replaced = BindingExpression.SetPhysicalToken(added, PhysicalToken.Button("joy2", 5));
        Assert.Equal("joy2.b5?0 | keyboard.e?0 | semantical.engine?0", replaced);

        string cleared = BindingExpression.SetPhysicalToken(replaced, null);
        Assert.Equal("keyboard.e?0 | semantical.engine?0", cleared);
    }

    [Fact]
    public void SetPhysicalToken_GearSelector_KeepsSemanticalOnlyWhenCleared()
    {
        string original = "joy2.b16?0 | semantical.gearsel1tgl?0";

        Assert.Equal(
            "joy2.b7?0 | semantical.gearsel1tgl?0",
            BindingExpression.SetPhysicalToken(original, PhysicalToken.Button("joy2", 7)));
        Assert.Equal(
            "semantical.gearsel1tgl?0",
            BindingExpression.SetPhysicalToken(original, null));
        Assert.Equal(
            "joy2.b16?0 | semantical.gearsel1tgl?0",
            BindingExpression.SetPhysicalToken(original, PhysicalToken.Button("joy2", 16)));
    }

    [Fact]
    public void SetPhysicalToken_EmptyExpression_AndSolePhysicalTerm()
    {
        PhysicalToken pov = PhysicalToken.PointOfView("joy2", 1, "up");

        Assert.Equal("joy2.pov1_up?0", BindingExpression.SetPhysicalToken("", pov));
        Assert.Equal("", BindingExpression.SetPhysicalToken("joy2.pov1_up?0", null));
        Assert.Equal("", BindingExpression.SetPhysicalToken("joy2.b23?0", null));
    }

    [Fact]
    public void SetPhysicalToken_OnComplexExpression_OrAxisToken_Throws()
    {
        Assert.Throws<MappingValidationException>(() =>
            BindingExpression.SetPhysicalToken("memory(j_steer_c?1, normalize(j_steer?0))", PhysicalToken.Button("joy2", 1)));
        Assert.Throws<MappingValidationException>(() =>
            BindingExpression.SetPhysicalToken("keyboard.e?0", PhysicalToken.Axis("joy2", "x")));
    }

    [Fact]
    public void FindJoystickTokens_FindsButtonsPovAndAxes_EvenInsideComplexExpressions()
    {
        IReadOnlyList<PhysicalToken> tokens = BindingExpression.FindJoystickTokens(
            "memory(joy2.b5?0 | joy2.pov1_left?0 | joy.x) - semantical.camlr?0");

        Assert.Equal(3, tokens.Count);
        Assert.Contains(tokens, t => t.Binding == "joy2.b5" && t.Kind == PhysicalTokenKind.Button);
        Assert.Contains(tokens, t => t.Binding == "joy2.pov1_left" && t.Kind == PhysicalTokenKind.PointOfView);
        Assert.Contains(tokens, t => t.Binding == "joy.x" && t.Kind == PhysicalTokenKind.Axis);
        Assert.Empty(BindingExpression.FindJoystickTokens("keyboard.e?0 | semantical.engine?0"));
        Assert.Empty(BindingExpression.FindJoystickTokens(""));
    }

    [Fact]
    public void Catalog_HasUniqueNames_WithValidCategoriesAndLabels()
    {
        IReadOnlyList<MappingActionDefinition> all = MappingCatalog.All;

        Assert.True(all.Count >= 140);
        Assert.Equal(all.Count, all.Select(a => a.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(all, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.Label));
            Assert.Contains(a.Category, MappingCategories.Order);
            Assert.Equal(a.Name, a.Name.ToLowerInvariant());
            Assert.DoesNotContain(" ", a.Name);
        });
        Assert.Equal("Ligar/desligar motor", MappingCatalog.GetLabel("engine"));
        Assert.Null(MappingCatalog.GetLabel("steering"));
    }

    [Fact]
    public void Catalog_OnRealFixture_ResolvesEveryListedActionAsEditable()
    {
        ControlsDocument document = ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));
        IReadOnlyList<MappingActionBinding> resolved = MappingCatalog.Resolve(document);

        Assert.Equal(MappingCatalog.All.Count, resolved.Count);
        Assert.All(resolved, binding =>
        {
            Assert.True(binding.Analysis.IsEditable, $"Ação do catálogo não editável: {binding.Name} = {binding.Expression}");
            Assert.Equal(binding.Definition.Name, binding.Name);
            Assert.Equal(binding.Line.Expression, binding.Expression);
        });

        MappingActionBinding gearSel = resolved.Single(b => b.Name == "gearsel1tgl");
        Assert.Equal("joy2.b16", Assert.Single(gearSel.Analysis.PhysicalTokens).Binding);
        Assert.Equal("semantical.gearsel1tgl?0", gearSel.Expression.Split('|')[1].Trim());

        Assert.Empty(resolved.Single(b => b.Name == "engine").Analysis.PhysicalTokens);
        Assert.Equal("joy2.b23", Assert.Single(resolved.Single(b => b.Name == "gear1").Analysis.PhysicalTokens).Binding);

        // Ações compostas fora do catálogo continuam fora da lista.
        Assert.DoesNotContain(resolved, b => b.Name is "steering" or "clutch" or "looklranaraw");
    }

    [Fact]
    public void Catalog_Resolve_SkipsActionsMissingFromDocument()
    {
        ControlsDocument document = ControlsParser.Parse(SampleControls.Create());

        IReadOnlyList<MappingActionBinding> resolved = MappingCatalog.Resolve(document);

        Assert.Equal(["engine", "gear1"], resolved.Select(b => b.Name).ToArray());
        Assert.True(resolved.All(b => b.Analysis.IsEditable));
        Assert.Equal("joy2.b23", Assert.Single(resolved[1].Analysis.PhysicalTokens).Binding);
    }
}
