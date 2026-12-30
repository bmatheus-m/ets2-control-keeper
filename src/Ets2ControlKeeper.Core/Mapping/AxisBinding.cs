namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>
/// Lê e monta a expressão de uma linha "input &lt;função&gt;" do controls.sii.
/// A expressão editável é vazia (sem eixo) ou um único token de eixo (ex.: "joy2.x", "joy.y").
/// </summary>
public static class AxisBinding
{
    /// <summary>Devolve true quando a expressão é editável; token fica null para linha vazia.</summary>
    public static bool TryParseToken(string? expression, out PhysicalToken? token)
    {
        token = null;
        string text = (expression ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (PhysicalToken.TryParse(text, out PhysicalToken? parsed)
            && parsed is { Kind: PhysicalTokenKind.Axis }
            && AxisCodes.All.Contains(parsed.Code)
            && string.Equals(text, parsed.Binding, StringComparison.OrdinalIgnoreCase))
        {
            token = parsed;
            return true;
        }

        return false;
    }

    public static bool IsEditable(string? expression) => TryParseToken(expression, out _);

    /// <summary>Devolve a nova expressão da linha input: o token do eixo ou vazio para limpar.</summary>
    public static string SetToken(string? expression, PhysicalToken? token)
    {
        if (token is not null && token.Kind != PhysicalTokenKind.Axis)
        {
            throw new MappingValidationException("Linhas input só aceitam eixos analógicos; botões e POVs são vinculados a ações mix.");
        }

        if (!TryParseToken(expression, out _))
        {
            throw new MappingValidationException(
                "A linha input desta função usa uma expressão composta ou desconhecida e não pode ser editada pelo mapeador.");
        }

        return token?.Binding ?? string.Empty;
    }
}
