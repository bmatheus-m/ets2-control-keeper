using System.Text.RegularExpressions;

namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>Termo de uma expressão mix simples: ou um token físico de joystick, ou um termo lógico (keyboard.*, semantical.* etc.).</summary>
public sealed record BindingTerm(string Text, PhysicalToken? Physical, string? LogicalNamespace, string? LogicalName)
{
    public bool IsPhysical => Physical is not null;
}

public sealed class BindingExpressionInfo
{
    public bool IsEditable { get; init; }

    public string? Reason { get; init; }

    /// <summary>Termos na ordem original (vazio quando a expressão é vazia ou não editável).</summary>
    public IReadOnlyList<BindingTerm> Terms { get; init; } = Array.Empty<BindingTerm>();

    /// <summary>Todos os tokens físicos de joystick (botões, POV e eixos) presentes na expressão.</summary>
    public IReadOnlyList<PhysicalToken> PhysicalTokens { get; init; } = Array.Empty<PhysicalToken>();

    /// <summary>Apenas botões e POV (o que o mapeador consegue capturar).</summary>
    public IReadOnlyList<PhysicalToken> BindableTokens { get; init; } = Array.Empty<PhysicalToken>();

    public static BindingExpressionInfo NotEditable(string reason) => new() { IsEditable = false, Reason = reason };
}

/// <summary>
/// Lê e edita apenas os tokens físicos de joystick de uma linha "mix &lt;ação&gt;".
/// Termos keyboard.*, mouse.*, ui_joy.*, semantical.* e o restante do arquivo são preservados.
/// </summary>
public static class BindingExpression
{
    private static readonly Regex JoyTokenRegex = new(
        @"(?<![A-Za-z0-9_])(?<slot>joy[0-9]*)\.(?<code>b[0-9]{1,3}|pov[1-4]_(?:up|down|left|right)|(?:r[xyz]|sl[12]|[xyz])[0-9]?)(?:\?0)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> AllowedLogicalNamespaces = new(StringComparer.OrdinalIgnoreCase)
    {
        "keyboard",
        "mouse",
        "ui_joy",
        "semantical",
    };

    public static BindingExpressionInfo Analyze(string? expression)
    {
        string text = (expression ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return new BindingExpressionInfo { IsEditable = true };
        }

        List<string>? segments = SplitTopLevelOr(text);
        if (segments is null)
        {
            return BindingExpressionInfo.NotEditable(
                "A expressão usa operadores ou parênteses que o mapeador não altera.");
        }

        var terms = new List<BindingTerm>();
        foreach (string segment in segments)
        {
            BindingTerm? term = ParseTerm(segment);
            if (term is null)
            {
                return BindingExpressionInfo.NotEditable(
                    "A ação usa uma expressão composta (ex.: memory(), modifier(), &, +, -); o mapeador só edita listas simples de botões, teclas e mouse.");
            }

            terms.Add(term);
        }

        List<PhysicalToken> physical = terms
            .Where(t => t.Physical is not null)
            .Select(t => t.Physical!)
            .ToList();

        return new BindingExpressionInfo
        {
            IsEditable = true,
            Terms = terms,
            PhysicalTokens = physical,
            BindableTokens = physical.Where(t => t.IsBindable).ToList(),
        };
    }

    /// <summary>Lista todos os tokens de joystick citados em qualquer expressão, mesmo dentro de memory()/modifier().</summary>
    public static IReadOnlyList<PhysicalToken> FindJoystickTokens(string? expression)
    {
        var result = new List<PhysicalToken>();
        if (string.IsNullOrEmpty(expression))
        {
            return result;
        }

        foreach (Match match in JoyTokenRegex.Matches(expression))
        {
            string text = $"{match.Groups["slot"].Value}.{match.Groups["code"].Value}";
            if (PhysicalToken.TryParse(text, out PhysicalToken? token) && token is not null && !result.Contains(token))
            {
                result.Add(token);
            }
        }

        return result;
    }

    /// <summary>
    /// Devolve a expressão com os tokens físicos de joystick substituídos pelo token informado (ou removidos, se null).
    /// O novo token entra no início; os termos lógicos mantêm a ordem original.
    /// </summary>
    public static string SetPhysicalToken(string? expression, PhysicalToken? token)
    {
        if (token is not null && !token.IsBindable)
        {
            throw new MappingValidationException("O mapeador só vincula botões e POVs; eixos analógicos não podem ser capturados.");
        }

        BindingExpressionInfo info = Analyze(expression);
        if (!info.IsEditable)
        {
            throw new MappingValidationException(info.Reason ?? "A expressão desta ação não pode ser editada pelo mapeador.");
        }

        var parts = new List<string>();
        if (token is not null)
        {
            parts.Add(token.ExpressionTerm);
        }

        parts.AddRange(info.Terms.Where(t => !t.IsPhysical).Select(t => t.Text));
        return string.Join(" | ", parts);
    }

    private static List<string>? SplitTopLevelOr(string text)
    {
        var segments = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '(' or '[')
            {
                depth++;
            }
            else if (c is ')' or ']')
            {
                depth--;
                if (depth < 0)
                {
                    return null;
                }
            }
            else if (c == '|' && depth == 0)
            {
                segments.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        if (depth != 0)
        {
            return null;
        }

        segments.Add(text[start..].Trim());
        return segments.Any(s => s.Length == 0) ? null : segments;
    }

    private static BindingTerm? ParseTerm(string segment)
    {
        int dot = segment.IndexOf('.');
        if (dot <= 0 || dot != segment.LastIndexOf('.'))
        {
            return null;
        }

        string ns = segment[..dot];
        string rest = segment[(dot + 1)..];

        if (PhysicalToken.IsValidSlot(ns))
        {
            string code = rest.EndsWith("?0", StringComparison.Ordinal) ? rest[..^2] : rest;
            if (!PhysicalToken.TryParse($"{ns}.{code}", out PhysicalToken? token) || token is null)
            {
                return null;
            }

            return new BindingTerm(segment, token, null, null);
        }

        if (!AllowedLogicalNamespaces.Contains(ns) || !rest.EndsWith("?0", StringComparison.Ordinal))
        {
            return null;
        }

        string name = rest[..^2];
        if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        {
            return null;
        }

        return new BindingTerm(segment, null, ns.ToLowerInvariant(), name);
    }
}
