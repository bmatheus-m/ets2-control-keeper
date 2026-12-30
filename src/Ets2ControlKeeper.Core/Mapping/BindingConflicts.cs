using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>Outra ação do controls.sii que usa o mesmo botão/POV físico.</summary>
public sealed record BindingConflict(
    string ActionName,
    string Label,
    string Expression,
    bool Editable)
{
    public string DisplayName
    {
        get
        {
            if (MappingCatalog.Find(ActionName) is not null)
            {
                return MappingCatalog.DisplayName(ActionName);
            }

            return MappingAxisCatalog.Find(ActionName) is not null ? MappingAxisCatalog.DisplayName(ActionName) : ActionName;
        }
    }

    /// <summary>Rótulo curto para botões ("Limpar botão de Buzina").</summary>
    public string ShortLabel => string.IsNullOrWhiteSpace(Label) || string.Equals(Label, ActionName, StringComparison.Ordinal)
        ? ActionName
        : Label;
}

/// <summary>
/// Encontra conflitos de um token físico: outras linhas "mix" que também citam o mesmo botão/POV.
/// Aceita as expressões efetivas (com edições pendentes) para que limpar outra ação resolva o conflito na hora.
/// </summary>
public static class BindingConflicts
{
    public static IReadOnlyList<BindingConflict> Find(
        ControlsDocument document,
        string actionName,
        PhysicalToken token,
        IReadOnlyDictionary<string, string>? effectiveExpressions = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(token);

        var result = new List<BindingConflict>();
        foreach (ControlsLine line in document.Lines)
        {
            if (!string.Equals(line.Kind, "mix", StringComparison.Ordinal)
                || string.Equals(line.Name, actionName, StringComparison.Ordinal))
            {
                continue;
            }

            string expression = line.Expression;
            if (effectiveExpressions is not null
                && effectiveExpressions.TryGetValue(line.Name, out string? effective)
                && effective is not null)
            {
                expression = effective;
            }

            if (!BindingExpression.FindJoystickTokens(expression).Contains(token))
            {
                continue;
            }

            BindingExpressionInfo info = BindingExpression.Analyze(expression);
            result.Add(new BindingConflict(
                line.Name,
                MappingCatalog.GetLabel(line.Name) ?? line.Name,
                expression,
                info.IsEditable));
        }

        return result;
    }
}

/// <summary>
/// Encontra conflitos de um eixo físico: outras linhas "input" do controls.sii que apontam para o mesmo eixo.
/// Aceita as expressões efetivas (com edições pendentes) para que limpar outra função resolva o conflito na hora.
/// </summary>
public static class AxisConflicts
{
    public static IReadOnlyList<BindingConflict> Find(
        ControlsDocument document,
        string inputName,
        PhysicalToken token,
        IReadOnlyDictionary<string, string>? effectiveInputs = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(token);

        var result = new List<BindingConflict>();
        if (token.Kind != PhysicalTokenKind.Axis)
        {
            return result;
        }

        foreach (ControlsLine line in document.Lines)
        {
            if (!string.Equals(line.Kind, "input", StringComparison.Ordinal)
                || string.Equals(line.Name, inputName, StringComparison.Ordinal))
            {
                continue;
            }

            string expression = line.Expression;
            if (effectiveInputs is not null
                && effectiveInputs.TryGetValue(line.Name, out string? effective)
                && effective is not null)
            {
                expression = effective;
            }

            if (!AxisBinding.TryParseToken(expression, out PhysicalToken? axis) || axis != token)
            {
                continue;
            }

            result.Add(new BindingConflict(
                line.Name,
                MappingAxisCatalog.GetLabel(line.Name) ?? line.Name,
                expression,
                true));
        }

        return result;
    }
}
