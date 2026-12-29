using System.Text.RegularExpressions;
using Ets2ControlKeeper.Core.Models;

namespace Ets2ControlKeeper.Core.Sii;

public sealed class ControlsFormatException : Exception
{
    public ControlsFormatException(string message) : base(message)
    {
    }
}

public sealed record ControlsLine(
    int Index,
    int RawLineIndex,
    string Kind,
    string Name,
    string Content,
    string Rest)
{
    public string LogicalKey => $"{Kind}:{Name}";

    public string Expression
    {
        get
        {
            if (Rest.Length >= 2 && Rest[0] == '`' && Rest[^1] == '`')
            {
                return Rest[1..^1];
            }

            return Rest.Trim();
        }
    }
}

public sealed record ControlsDevice(
    string Slot,
    string InstanceGuid,
    string ProductGuid,
    ControlsLine Line)
{
    private static readonly Regex Di8Regex = new(
        @"^di8\.'\{(?<instance>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\}\|\{(?<product>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\}'$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParse(ControlsLine line, out ControlsDevice? device)
    {
        device = null;
        if (!string.Equals(line.Kind, "device", StringComparison.Ordinal))
        {
            return false;
        }

        Match match = Di8Regex.Match(line.Expression.Trim());
        if (!match.Success)
        {
            return false;
        }

        device = new ControlsDevice(
            line.Name,
            DeviceIdFormatter.NormalizeGuid(match.Groups["instance"].Value),
            DeviceIdFormatter.NormalizeGuid(match.Groups["product"].Value),
            line);
        return true;
    }
}

/// <summary>
/// Documento controls.sii imutável com renderização que preserva todas as linhas não alteradas.
/// </summary>
public sealed class ControlsDocument
{
    private readonly string[] _rawLines;
    private readonly Dictionary<string, ControlsLine> _byKey;

    internal ControlsDocument(
        string originalText,
        IReadOnlyList<ControlsLine> lines,
        string[] rawLines,
        string newLine,
        bool endsWithNewLine,
        int version,
        int declaredLineCount)
    {
        OriginalText = originalText;
        Lines = lines;
        _rawLines = rawLines;
        NewLine = newLine;
        EndsWithNewLine = endsWithNewLine;
        Version = version;
        DeclaredLineCount = declaredLineCount;

        _byKey = new Dictionary<string, ControlsLine>(StringComparer.Ordinal);
        foreach (ControlsLine line in lines)
        {
            _byKey[line.LogicalKey] = line;
        }

        var devices = new List<ControlsDevice>();
        foreach (ControlsLine line in lines)
        {
            if (ControlsDevice.TryParse(line, out ControlsDevice? device) && device is not null)
            {
                devices.Add(device);
            }
        }

        Devices = devices;
    }

    public string OriginalText { get; }

    public int Version { get; }

    public int DeclaredLineCount { get; }

    public string NewLine { get; }

    public bool EndsWithNewLine { get; }

    public IReadOnlyList<ControlsLine> Lines { get; }

    public IReadOnlyDictionary<string, ControlsLine> ByKey => _byKey;

    public IReadOnlyList<ControlsDevice> Devices { get; }

    public ControlsLine? Find(string kind, string name) =>
        _byKey.TryGetValue($"{kind}:{name}", out ControlsLine? line) ? line : null;

    public string? GetConstant(string name) => Find("constant", name)?.Expression;

    public double? GetConstantAsDouble(string name) =>
        double.TryParse(GetConstant(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
            ? value
            : null;

    public string? GetInput(string name) => Find("input", name)?.Expression;

    public string RenderUnchanged() => RenderWithReplacements(null);

    /// <summary>Substitui apenas o conteúdo entre aspas das linhas cuja chave lógica estiver no dicionário.</summary>
    public string RenderWithReplacements(IReadOnlyDictionary<string, string>? newContentByKey)
    {
        string[] output = (string[])_rawLines.Clone();

        if (newContentByKey is not null)
        {
            foreach (KeyValuePair<string, string> replacement in newContentByKey)
            {
                if (!_byKey.TryGetValue(replacement.Key, out ControlsLine? line))
                {
                    continue;
                }

                string raw = _rawLines[line.RawLineIndex];
                int firstQuote = raw.IndexOf('"');
                int lastQuote = raw.LastIndexOf('"');
                if (firstQuote < 0 || lastQuote <= firstQuote)
                {
                    throw new ControlsFormatException($"Linha {line.Index} sem aspas delimitadoras.");
                }

                output[line.RawLineIndex] = string.Concat(
                    raw.AsSpan(0, firstQuote + 1),
                    replacement.Value,
                    raw.AsSpan(lastQuote));
            }
        }

        string joined = string.Join(NewLine, output);
        return EndsWithNewLine ? joined + NewLine : joined;
    }
}

public static class ControlsParser
{
    private static readonly Regex ConfigLineRegex = new(
        @"^(?<prefix>\s*)config_lines\[(?<index>\d+)\]:\s*""(?<content>[^""]*)""\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex VersionRegex = new(
        @"^\s*version:\s*(?<value>\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LineCountRegex = new(
        @"^\s*config_lines:\s*(?<value>\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static ControlsDocument Parse(string text)
    {
        if (text is null)
        {
            throw new ControlsFormatException("Arquivo de controles vazio.");
        }

        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ControlsFormatException("Arquivo de controles vazio.");
        }

        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        bool endsWithNewLine = text.EndsWith(newLine, StringComparison.Ordinal);
        string body = endsWithNewLine ? text[..^newLine.Length] : text;
        string[] rawLines = body.Split(newLine, StringSplitOptions.None);

        string? firstNonEmpty = rawLines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l));
        if (!string.Equals(firstNonEmpty?.Trim(), "SiiNunit", StringComparison.Ordinal))
        {
            throw new ControlsFormatException("Cabeçalho 'SiiNunit' não encontrado.");
        }

        if (!rawLines.Any(l => l.Trim() == "{") || !rawLines.Any(l => l.Trim() == "}"))
        {
            throw new ControlsFormatException("Bloco SII incompleto.");
        }

        int? version = null;
        int? declaredCount = null;
        var lines = new List<ControlsLine>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        for (int rawIndex = 0; rawIndex < rawLines.Length; rawIndex++)
        {
            string raw = rawLines[rawIndex];

            Match lineMatch = ConfigLineRegex.Match(raw);
            if (lineMatch.Success)
            {
                int index = int.Parse(lineMatch.Groups["index"].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (index != lines.Count)
                {
                    throw new ControlsFormatException(
                        $"Índice config_lines[{index}] fora de ordem (esperado {lines.Count}).");
                }

                string content = lineMatch.Groups["content"].Value;
                ControlsLine parsed = ParseContent(index, rawIndex, content);
                if (!seenKeys.Add(parsed.LogicalKey))
                {
                    throw new ControlsFormatException($"Chave duplicada: {parsed.LogicalKey}.");
                }

                lines.Add(parsed);
                continue;
            }

            Match versionMatch = VersionRegex.Match(raw);
            if (versionMatch.Success && version is null)
            {
                version = int.Parse(versionMatch.Groups["value"].Value, System.Globalization.CultureInfo.InvariantCulture);
                continue;
            }

            Match countMatch = LineCountRegex.Match(raw);
            if (countMatch.Success && declaredCount is null)
            {
                declaredCount = int.Parse(countMatch.Groups["value"].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        if (version is null)
        {
            throw new ControlsFormatException("Campo 'version' não encontrado.");
        }

        if (declaredCount is null)
        {
            throw new ControlsFormatException("Campo 'config_lines' não encontrado.");
        }

        if (declaredCount.Value <= 0)
        {
            throw new ControlsFormatException("Arquivo de controles não contém linhas de configuração.");
        }

        if (lines.Count != declaredCount.Value)
        {
            throw new ControlsFormatException(
                $"Quantidade de linhas diverge do cabeçalho: declarado {declaredCount.Value}, encontrado {lines.Count}.");
        }

        return new ControlsDocument(
            text,
            lines,
            rawLines,
            newLine,
            endsWithNewLine,
            version.Value,
            declaredCount.Value);
    }

    public static string BuildContent(string kind, string name, string rest) => $"{kind} {name} {rest}";

    private static ControlsLine ParseContent(int index, int rawLineIndex, string content)
    {
        int firstSpace = content.IndexOf(' ');
        if (firstSpace <= 0)
        {
            throw new ControlsFormatException($"Linha {index}: conteúdo inválido.");
        }

        int secondSpace = content.IndexOf(' ', firstSpace + 1);
        string kind;
        string name;
        string rest;
        if (secondSpace < 0)
        {
            kind = content[..firstSpace];
            name = content[(firstSpace + 1)..];
            rest = string.Empty;
        }
        else
        {
            kind = content[..firstSpace];
            name = content[(firstSpace + 1)..secondSpace];
            rest = content[(secondSpace + 1)..];
        }

        if (!IsToken(kind) || !IsToken(name))
        {
            throw new ControlsFormatException($"Linha {index}: tipo ou nome inválido ('{content}').");
        }

        bool backtickKind = kind is "device" or "input" or "mix";
        if (backtickKind)
        {
            if (rest.Length < 2 || rest[0] != '`' || rest[^1] != '`')
            {
                throw new ControlsFormatException(
                    $"Linha {index} ({kind} {name}): expressão deve estar entre crases.");
            }
        }
        else if (string.IsNullOrWhiteSpace(rest))
        {
            throw new ControlsFormatException($"Linha {index} ({kind} {name}): valor ausente.");
        }

        return new ControlsLine(index, rawLineIndex, kind, name, content, rest);
    }

    private static bool IsToken(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return true;
    }
}
