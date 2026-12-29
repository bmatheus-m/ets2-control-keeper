using System.Globalization;
using System.Text.RegularExpressions;

namespace Ets2ControlKeeper.Core.Mapping;

public enum PhysicalTokenKind
{
    Button,
    PointOfView,
    Axis,
}

/// <summary>
/// Token físico de um slot de joystick no controls.sii (ex.: joy2.b17, joy2.pov1_left, joy2.x).
/// Botões e POV aparecem nas expressões como "joy2.b17?0" / "joy2.pov1_left?0"; eixos como "joy2.x".
/// </summary>
public sealed record PhysicalToken(string Slot, PhysicalTokenKind Kind, string Code, int Number, string? Direction = null)
{
    private static readonly Regex SlotRegex = new(@"^joy[0-9]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex ButtonRegex = new(@"^b(?<n>[0-9]{1,3})$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PovRegex = new(@"^pov(?<n>[1-4])_(?<dir>up|down|left|right)$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex AxisRegex = new(@"^(?:r[xyz]|sl[12]|[xyz])[0-9]?$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static PhysicalToken Button(string slot, int number)
    {
        if (number is < 1 or > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(number), "Número de botão fora do intervalo 1..128.");
        }

        return new PhysicalToken(NormalizeSlot(slot), PhysicalTokenKind.Button, $"b{number}", number);
    }

    public static PhysicalToken PointOfView(string slot, int pov, string direction)
    {
        if (pov is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(pov), "POV fora do intervalo 1..4.");
        }

        string dir = (direction ?? string.Empty).Trim().ToLowerInvariant();
        if (dir is not ("up" or "down" or "left" or "right"))
        {
            throw new ArgumentException("Direção de POV inválida.", nameof(direction));
        }

        return new PhysicalToken(NormalizeSlot(slot), PhysicalTokenKind.PointOfView, $"pov{pov}_{dir}", pov, dir);
    }

    public static PhysicalToken Axis(string slot, string code)
    {
        string normalized = (code ?? string.Empty).Trim().ToLowerInvariant();
        if (!AxisRegex.IsMatch(normalized))
        {
            throw new ArgumentException("Código de eixo inválido.", nameof(code));
        }

        return new PhysicalToken(NormalizeSlot(slot), PhysicalTokenKind.Axis, normalized, 0);
    }

    /// <summary>Forma curta usada no arquivo e nos identificadores (ex.: joy2.b17).</summary>
    public string Binding => $"{Slot}.{Code}";

    /// <summary>Termo como aparece dentro da expressão de uma linha mix (ex.: joy2.b17?0).</summary>
    public string ExpressionTerm => Kind == PhysicalTokenKind.Axis ? Binding : $"{Binding}?0";

    public bool IsBindable => Kind is PhysicalTokenKind.Button or PhysicalTokenKind.PointOfView;

    public string DisplayLabel => Kind switch
    {
        PhysicalTokenKind.Button => $"Botão {Number}",
        PhysicalTokenKind.PointOfView => $"POV {Number} {DirectionArrow(Direction)}",
        _ => $"Eixo {Code.ToUpperInvariant()}",
    };

    public string DisplayWithSlot => $"{DisplayLabel} ({Binding})";

    public static string DirectionArrow(string? direction) => direction switch
    {
        "up" => "↑",
        "down" => "↓",
        "left" => "←",
        "right" => "→",
        _ => "?",
    };

    public static bool IsValidSlot(string? slot) =>
        !string.IsNullOrWhiteSpace(slot) && SlotRegex.IsMatch(slot);

    /// <summary>Aceita "joy2.b17", "joy2.b17?0", "joy2.pov1_left?0" e "joy2.x".</summary>
    public static bool TryParse(string? text, out PhysicalToken? token)
    {
        token = null;
        string value = (text ?? string.Empty).Trim();
        if (value.EndsWith("?0", StringComparison.Ordinal))
        {
            value = value[..^2];
        }

        int dot = value.IndexOf('.');
        if (dot <= 0 || dot != value.LastIndexOf('.'))
        {
            return false;
        }

        string slot = value[..dot];
        string code = value[(dot + 1)..].ToLowerInvariant();
        if (!IsValidSlot(slot))
        {
            return false;
        }

        string normalizedSlot = slot.ToLowerInvariant();
        Match button = ButtonRegex.Match(code);
        if (button.Success)
        {
            int number = int.Parse(button.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (number is < 1 or > 128)
            {
                return false;
            }

            token = new PhysicalToken(normalizedSlot, PhysicalTokenKind.Button, code, number);
            return true;
        }

        Match pov = PovRegex.Match(code);
        if (pov.Success)
        {
            int index = int.Parse(pov.Groups["n"].Value, CultureInfo.InvariantCulture);
            string dir = pov.Groups["dir"].Value.ToLowerInvariant();
            token = new PhysicalToken(normalizedSlot, PhysicalTokenKind.PointOfView, code, index, dir);
            return true;
        }

        if (AxisRegex.IsMatch(code))
        {
            token = new PhysicalToken(normalizedSlot, PhysicalTokenKind.Axis, code, 0);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Converte o valor de POV do DirectInput (centésimos de grau, 0 = cima) em direção cardinal do ETS2.
    /// Retorna null para centro (-1) e diagonais.
    /// </summary>
    public static string? PovDirectionFromDegrees(int value) => value switch
    {
        0 => "up",
        9000 => "right",
        18000 => "down",
        27000 => "left",
        _ => null,
    };

    public static bool IsPovDiagonal(int value) =>
        value > 0 && value < 36000 && value % 4500 == 0 && value % 9000 != 0;

    private static string NormalizeSlot(string slot)
    {
        if (!IsValidSlot(slot))
        {
            throw new ArgumentException($"Slot de joystick inválido: '{slot}'.", nameof(slot));
        }

        return slot.Trim().ToLowerInvariant();
    }
}
