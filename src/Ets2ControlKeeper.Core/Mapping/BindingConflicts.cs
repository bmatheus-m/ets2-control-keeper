using Ets2ControlKeeper.Core.Sii;

namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>Outra ação do controls.sii que usa o mesmo botão/POV físico.</summary>
public sealed record BindingConflict(
    string ActionName,
    string Label,
    string Expression,
    bool Editable)
{
    public string DisplayName => MappingCatalog.DisplayName(ActionName);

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
