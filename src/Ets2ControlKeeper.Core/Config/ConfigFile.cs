using System.Text.RegularExpressions;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Utilities;

namespace Ets2ControlKeeper.Core.Config;

public sealed record ConfigOverlayResult(
    string Text,
    IReadOnlyList<KeyChange> Changes,
    bool HasFileChanges,
    int AddedCount,
    int ChangedCount,
    int EqualCount);

/// <summary>
/// Lê e sobrepõe chaves "uset chave "valor"" preservando comentários, linhas desconhecidas e quebras de linha.
/// </summary>
public static class ConfigFile
{
    private static readonly Regex QuotedLineRegex = new(
        @"^(?<indent>\s*)uset\s+(?<key>[A-Za-z0-9_]+)\s+""(?<value>[^""]*)""\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PlainLineRegex = new(
        @"^(?<indent>\s*)uset\s+(?<key>[A-Za-z0-9_]+)\s+(?<value>\S.*?)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex KeyRegex = new(@"^[A-Za-z0-9_]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const string HeaderLine = "# prism3d variable config data";

    public static bool TryParseLine(string rawLine, out string key, out string value)
    {
        Match match = QuotedLineRegex.Match(rawLine);
        if (!match.Success)
        {
            match = PlainLineRegex.Match(rawLine);
        }

        if (match.Success)
        {
            key = match.Groups["key"].Value;
            value = match.Groups["value"].Value;
            return true;
        }

        key = string.Empty;
        value = string.Empty;
        return false;
    }

    public static Dictionary<string, string> ExtractKeys(string text, IReadOnlyList<string> keys)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        string newLine = TextFile.DetectNewLine(text);
        string body = text.EndsWith(newLine, StringComparison.Ordinal) ? text[..^newLine.Length] : text;
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string rawLine in body.Split(newLine, StringSplitOptions.None))
        {
            if (TryParseLine(rawLine, out string key, out string value))
            {
                found[key] = value;
            }
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in keys)
        {
            if (found.TryGetValue(key, out string? value))
            {
                result[key] = value;
            }
        }

        return result;
    }

    public static string? ExtractValue(string text, string key)
    {
        Dictionary<string, string> found = ExtractKeys(text, [key]);
        return found.TryGetValue(key, out string? value) ? value : null;
    }

    public static ConfigOverlayResult Overlay(
        string? existingText,
        IReadOnlyDictionary<string, string> settings,
        string scope,
        string defaultNewLine = "\r\n")
    {
        ValidateSettings(settings);

        if (existingText is null)
        {
            return CreateNew(settings, scope, defaultNewLine);
        }

        string originalText = existingText;
        if (existingText.Length > 0 && existingText[0] == '\uFEFF')
        {
            existingText = existingText[1..];
        }

        string newLine = existingText.Length == 0 ? defaultNewLine : TextFile.DetectNewLine(existingText);
        bool endsWithNewLine = existingText.Length == 0 || existingText.EndsWith(newLine, StringComparison.Ordinal);
        string body = existingText.Length == 0
            ? string.Empty
            : endsWithNewLine ? existingText[..^newLine.Length] : existingText;
        List<string> rawLines = existingText.Length == 0
            ? new List<string>()
            : body.Split(newLine, StringSplitOptions.None).ToList();

        var changes = new List<KeyChange>();
        var lineIndicesByKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var oldValueByKey = new Dictionary<string, string>(StringComparer.Ordinal);

        for (int i = 0; i < rawLines.Count; i++)
        {
            if (TryParseLine(rawLines[i], out string key, out string value))
            {
                if (!lineIndicesByKey.TryGetValue(key, out List<int>? indices))
                {
                    indices = new List<int>();
                    lineIndicesByKey[key] = indices;
                }

                indices.Add(i);
                oldValueByKey[key] = value;
            }
        }

        int added = 0;
        int changed = 0;
        int equal = 0;
        var linesToAppend = new List<string>();

        foreach (string key in OrderKeys(settings.Keys))
        {
            string newValue = settings[key];
            if (oldValueByKey.TryGetValue(key, out string? oldValue))
            {
                bool isChanged = !string.Equals(oldValue, newValue, StringComparison.Ordinal);
                changes.Add(new KeyChange(scope, key, oldValue, newValue, isChanged, ConfigKeys.GetLabel(key)));
                if (isChanged)
                {
                    changed++;
                    foreach (int lineIndex in lineIndicesByKey[key])
                    {
                        string indent = GetIndent(rawLines[lineIndex]);
                        rawLines[lineIndex] = $"{indent}uset {key} \"{newValue}\"";
                    }
                }
                else
                {
                    equal++;
                }
            }
            else
            {
                added++;
                changes.Add(new KeyChange(scope, key, null, newValue, true, ConfigKeys.GetLabel(key)));
                linesToAppend.Add($"uset {key} \"{newValue}\"");
            }
        }

        if (added == 0 && changed == 0)
        {
            return new ConfigOverlayResult(originalText, changes, false, 0, 0, equal);
        }

        if (rawLines.Count == 0)
        {
            rawLines.Add(HeaderLine);
            rawLines.Add(string.Empty);
        }

        rawLines.AddRange(linesToAppend);
        string result = string.Join(newLine, rawLines) + newLine;
        return new ConfigOverlayResult(result, changes, true, added, changed, equal);
    }

    private static ConfigOverlayResult CreateNew(
        IReadOnlyDictionary<string, string> settings,
        string scope,
        string newLine)
    {
        var changes = new List<KeyChange>();
        var lines = new List<string> { HeaderLine, string.Empty };
        foreach (string key in OrderKeys(settings.Keys))
        {
            string value = settings[key];
            lines.Add($"uset {key} \"{value}\"");
            changes.Add(new KeyChange(scope, key, null, value, true, ConfigKeys.GetLabel(key)));
        }

        string text = string.Join(newLine, lines) + newLine;
        return new ConfigOverlayResult(text, changes, settings.Count > 0, settings.Count, 0, 0);
    }

    /// <summary>Mantém a ordem canônica das chaves conhecidas e preserva chaves extras na ordem original.</summary>
    private static IEnumerable<string> OrderKeys(IEnumerable<string> keys)
    {
        List<string> list = keys.Distinct(StringComparer.Ordinal).ToList();
        var knownOrder = new List<string>();
        knownOrder.AddRange(ConfigKeys.LocalControlKeys);
        knownOrder.AddRange(ConfigKeys.DrivingAidKeys);
        foreach (string key in knownOrder)
        {
            if (list.Contains(key))
            {
                yield return key;
            }
        }

        foreach (string key in list)
        {
            if (!knownOrder.Contains(key))
            {
                yield return key;
            }
        }
    }

    private static string GetIndent(string rawLine)
    {
        int i = 0;
        while (i < rawLine.Length && char.IsWhiteSpace(rawLine[i]))
        {
            i++;
        }

        return rawLine[..i];
    }

    private static void ValidateSettings(IReadOnlyDictionary<string, string> settings)
    {
        foreach (KeyValuePair<string, string> pair in settings)
        {
            if (!KeyRegex.IsMatch(pair.Key))
            {
                throw new PresetValidationException($"Chave de configuração inválida: '{pair.Key}'.");
            }

            if (pair.Value is null || pair.Value.Contains('"') || pair.Value.Contains('\r') || pair.Value.Contains('\n'))
            {
                throw new PresetValidationException($"Valor inválido para a chave '{pair.Key}'.");
            }
        }
    }
}
