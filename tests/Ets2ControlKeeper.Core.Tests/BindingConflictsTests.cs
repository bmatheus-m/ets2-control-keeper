using Ets2ControlKeeper.Core.Mapping;
using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Tests;

public class BindingConflictsTests
{
    private static ControlsDocument Fixture() => ControlsParser.Parse(TestPaths.ReadFixture("controls-v32-real.sii"));

    [Fact]
    public void Find_RealFixture_GearSelectorButtonIsUsedByGearSelAction()
    {
        ControlsDocument document = Fixture();
        PhysicalToken b16 = PhysicalToken.Button("joy2", 16);

        IReadOnlyList<BindingConflict> forEngine = BindingConflicts.Find(document, "engine", b16);

        BindingConflict conflict = Assert.Single(forEngine);
        Assert.Equal("gearsel1tgl", conflict.ActionName);
        Assert.Equal("Alternar faixa do câmbio (range)", conflict.Label);
        Assert.True(conflict.Editable);
        Assert.Equal("Alternar faixa do câmbio (range) (gearsel1tgl)", conflict.DisplayName);

        // Excluindo a própria ação, não sobra conflito.
        Assert.Empty(BindingConflicts.Find(document, "gearsel1tgl", b16));
        Assert.Empty(BindingConflicts.Find(document, "engine", PhysicalToken.Button("joy2", 10)));
    }

    [Fact]
    public void Find_UsesEffectiveExpressions_SoPendingClearsAndAssignmentsAreConsidered()
    {
        ControlsDocument document = Fixture();
        PhysicalToken b5 = PhysicalToken.Button("joy2", 5);

        // Sem edições: ninguém usa joy2.b5 no perfil real.
        Assert.Empty(BindingConflicts.Find(document, "engine", b5));

        var pending = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["engine"] = "joy2.b5?0 | keyboard.e?0 | semantical.engine?0",
            ["horn"] = "joy2.b5?0 | keyboard.h?0 | semantical.horn?0",
            ["gearsel1tgl"] = "semantical.gearsel1tgl?0",
        };

        IReadOnlyList<BindingConflict> conflicts = BindingConflicts.Find(document, "engine", b5, pending);
        BindingConflict horn = Assert.Single(conflicts);
        Assert.Equal("horn", horn.ActionName);
        Assert.Equal("Buzina", horn.ShortLabel);
        Assert.Equal("Buzina (horn)", horn.DisplayName);

        // Limpar o botão de gearsel1tgl resolve o conflito de joy2.b16 na hora.
        Assert.Empty(BindingConflicts.Find(document, "engine", PhysicalToken.Button("joy2", 16), pending));
    }

    [Fact]
    public void Find_CompositeExpressionWithJoystickToken_IsReportedAsNotEditable()
    {
        string text = SampleControls.Create(gear1Value: "joy2.b7").Replace(
            "mix steering `memory(j_steer_c?1, normalize(j_steer?0))`",
            "mix steering `memory(j_steer_c?1, normalize(j_steer?0)) + joy2.b23?0`");
        ControlsDocument document = ControlsParser.Parse(text);

        IReadOnlyList<BindingConflict> conflicts = BindingConflicts.Find(document, "engine", PhysicalToken.Button("joy2", 23));

        BindingConflict steering = Assert.Single(conflicts);
        Assert.Equal("steering", steering.ActionName);
        Assert.False(steering.Editable);
        Assert.Equal("steering", steering.DisplayName);
        Assert.Equal("steering", steering.ShortLabel);
    }

    [Fact]
    public void Find_EditableActionOutsideCatalog_IsOfferedAsEditable()
    {
        ControlsDocument document = Fixture();

        IReadOnlyList<BindingConflict> conflicts = BindingConflicts.Find(document, "engine", PhysicalToken.Button("joy2", 23));

        // gear1 (catálogo) e qualquer outra linha mix editável que use o mesmo botão.
        Assert.Contains(conflicts, c => c.ActionName == "gear1" && c.Editable);
        Assert.All(conflicts, c => Assert.NotEqual("engine", c.ActionName));
        Assert.DoesNotContain(conflicts, c => c.ActionName is "steering" or "camlr" or "looklranaraw" or "clutch");
    }
}
