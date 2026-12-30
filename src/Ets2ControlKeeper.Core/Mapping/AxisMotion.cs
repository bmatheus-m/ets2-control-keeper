namespace Ets2ControlKeeper.Core.Mapping;

/// <summary>Ordem dos eixos lidos do DirectInput e o código correspondente no controls.sii.</summary>
public static class AxisCodes
{
    public const int Count = 8;

    public static readonly IReadOnlyList<string> All = ["x", "y", "z", "rx", "ry", "rz", "sl1", "sl2"];

    /// <summary>Índices no DirectInput: X, Y, Z, Rx, Ry, Rz, Slider 0, Slider 1.</summary>
    public static string ToEtsCode(int index)
    {
        if (index < 0 || index >= All.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return All[index];
    }
}

public sealed record AxisMovement(int Index, string Code, int Delta);

/// <summary>
/// Detecta qual eixo analógico se afastou mais da posição de referência (repouso) além do limite.
/// Os valores vindos do DirectInput ficam na faixa 0..65535, com o repouso tipicamente em 32767
/// (eixos centralizados, como o volante) ou em 0 (pedais soltos).
/// </summary>
public static class AxisMotionDetector
{
    /// <summary>Cerca de 12% do curso total do eixo.</summary>
    public const int DefaultThreshold = 8000;

    public static AxisMovement? Detect(IReadOnlyList<int> baseline, IReadOnlyList<int> current, int threshold = DefaultThreshold)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);
        if (threshold <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(threshold));
        }

        int count = Math.Min(Math.Min(baseline.Count, current.Count), AxisCodes.Count);
        int bestIndex = -1;
        int bestDelta = 0;
        for (int i = 0; i < count; i++)
        {
            int delta = Math.Abs(current[i] - baseline[i]);
            if (delta >= threshold && delta > bestDelta)
            {
                bestIndex = i;
                bestDelta = delta;
            }
        }

        return bestIndex < 0 ? null : new AxisMovement(bestIndex, AxisCodes.ToEtsCode(bestIndex), bestDelta);
    }
}
